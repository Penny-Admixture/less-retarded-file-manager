using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LessRetardedFileManager;

// NTFS Master File Table reader. Read-only: opens the raw volume,
// parses the boot sector, follows the $MFT data runs, and streams
// FILE records. No directory walking, no per-file API calls.
public sealed class ScanStats
{
    public string Drive = "";
    public long RecordsRead;
    public long RecordsInUse;
    public long MftBytesRead;
    public long MftLogicalBytes;
    public int RecordSize;
    public int ClusterSize;
    public double ScanMs;
    public double IndexMs;
    public string VolumeLabel = "";
    public long VolumeTotalBytes;
    public long VolumeFreeBytes;
}

public sealed class MftScanner
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    private const uint GenericRead = 0x80000000;
    private const uint ShareReadWrite = 0x00000001 | 0x00000002;
    private const uint OpenExisting = 3;

    public ScanStats Stats { get; } = new ScanStats();

    public SearchIndex Scan(string driveLetter, Action<long>? progress = null)
    {
        string drive = driveLetter.Trim().TrimEnd(':', '\\').ToUpperInvariant();
        Stats.Drive = drive;
        var sw = Stopwatch.StartNew();

        string volumePath = "\\\\.\\" + drive + ":";
        using SafeFileHandle handle = CreateFile(volumePath, GenericRead,
            ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            throw new IOException(
                "Cannot open raw volume " + volumePath + " (Win32 error " + err +
                "). Run as administrator; NTFS drives only.");
        }
        using var stream = new FileStream(handle, FileAccess.Read, 1 << 20, false);

        // Boot sector / BIOS parameter block.
        byte[] boot = ReadAt(stream, 0, 512);
        string oem = Encoding.ASCII.GetString(boot, 3, 8);
        if (!oem.StartsWith("NTFS"))
            throw new IOException(drive + ": is not NTFS (OEM id '" + oem.Trim() + "').");
        int bytesPerSector = BitConverter.ToUInt16(boot, 11);
        int sectorsPerCluster = boot[13];
        if (sectorsPerCluster == 0 || (sectorsPerCluster & (sectorsPerCluster - 1)) != 0)
        {
            // Encoded as power-of-two shift on very large volumes.
            sectorsPerCluster = 1 << (256 - sectorsPerCluster);
        }
        int clusterSize = bytesPerSector * sectorsPerCluster;
        long mftLcn = BitConverter.ToInt64(boot, 48);
        sbyte clustersPerRecord = (sbyte)boot[64];
        int recordSize = clustersPerRecord < 0
            ? 1 << (-clustersPerRecord)
            : clustersPerRecord * clusterSize;
        Stats.ClusterSize = clusterSize;
        Stats.RecordSize = recordSize;

        // Record 0 is $MFT itself; its $DATA runs map the whole table.
        byte[] rec0 = ReadAt(stream, mftLcn * clusterSize, recordSize);
        RawRecord? mftRecord = MftRecordParser.Parse(rec0, bytesPerSector, 0, clusterSize);
        if (mftRecord == null)
            throw new IOException("Could not parse $MFT record 0.");
        List<DataRun> runs = MftRecordParser.ExtractDataRuns(rec0, bytesPerSector);
        if (runs.Count == 0)
            throw new IOException("$MFT has no data runs; refusing to guess.");
        long mftLogical = 0;
        foreach (RawData d in mftRecord.Data)
            if (d.StreamName.Length == 0) mftLogical = Math.Max(mftLogical, d.Logical);
        Stats.MftLogicalBytes = mftLogical;

        var records = new List<RawRecord>();
        long recordIndex = 0;
        const int chunkRecords = 4096;
        byte[] buffer = new byte[recordSize * chunkRecords];

        foreach (DataRun run in runs)
        {
            long runBytes = run.LengthClusters * clusterSize;
            long done = 0;
            while (done < runBytes)
            {
                int want = (int)Math.Min(buffer.Length, runBytes - done);
                want -= want % recordSize;
                if (want <= 0) break;
                stream.Position = (run.Lcn * clusterSize) + done;
                int got = ReadFully(stream, buffer, want);
                Stats.MftBytesRead += got;
                int count = got / recordSize;
                for (int i = 0; i < count; i++)
                {
                    var slice = new ReadOnlySpan<byte>(buffer, i * recordSize, recordSize);
                    RawRecord? rec = MftRecordParser.Parse(slice, bytesPerSector, recordIndex, clusterSize);
                    Stats.RecordsRead++;
                    if (rec != null && rec.InUse)
                    {
                        records.Add(rec);
                        Stats.RecordsInUse++;
                    }
                    recordIndex++;
                }
                done += got;
                progress?.Invoke(Stats.RecordsRead);
                if (got < want) break;
            }
        }
        Stats.ScanMs = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        SearchIndex index = IndexBuilder.Build(records, drive);
        Stats.IndexMs = sw.Elapsed.TotalMilliseconds;

        try
        {
            var di = new DriveInfo(drive + ":\\");
            Stats.VolumeLabel = di.VolumeLabel;
            Stats.VolumeTotalBytes = di.TotalSize;
            Stats.VolumeFreeBytes = di.TotalFreeSpace;
        }
        catch { /* label is decoration */ }
        return index;
    }

    private static byte[] ReadAt(Stream stream, long offset, int count)
    {
        var buf = new byte[count];
        stream.Position = offset;
        int got = ReadFully(stream, buf, count);
        if (got < count)
            throw new IOException("Short read at offset " + offset + ".");
        return buf;
    }

    private static int ReadFully(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = stream.Read(buffer, total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }
}

public readonly struct DataRun
{
    public readonly long Lcn;            // -1 = sparse hole
    public readonly long LengthClusters;
    public DataRun(long lcn, long lengthClusters)
    {
        Lcn = lcn;
        LengthClusters = lengthClusters;
    }
}

public static class MftRecordParser
{
    // Parse one FILE record. Returns null for unused/invalid records.
    // The buffer is copied before fixup so callers can reuse theirs.
    public static RawRecord? Parse(ReadOnlySpan<byte> raw, int bytesPerSector,
        long fallbackId, int clusterSize = 4096)
    {
        if (raw.Length < 48) return null;
        if (raw[0] != (byte)'F' || raw[1] != (byte)'I' ||
            raw[2] != (byte)'L' || raw[3] != (byte)'E')
            return null;

        byte[] rec = raw.ToArray();
        if (!ApplyFixup(rec, bytesPerSector)) return null;

        ushort flags = BitConverter.ToUInt16(rec, 22);
        var result = new RawRecord
        {
            InUse = (flags & 0x0001) != 0,
            IsDirectory = (flags & 0x0002) != 0,
            LinkCount = BitConverter.ToUInt16(rec, 18),
            BaseId = BitConverter.ToInt64(rec, 32) & 0x0000FFFFFFFFFFFFL,
        };
        long recordNumber = rec.Length >= 48
            ? BitConverter.ToUInt32(rec, 44) : 0;
        result.Id = recordNumber != 0 || fallbackId == 0 ? recordNumber : fallbackId;
        if (result.Id == 0 && fallbackId != 0) result.Id = fallbackId;
        if (!result.InUse) return result;

        int attrOffset = BitConverter.ToUInt16(rec, 20);
        int used = BitConverter.ToUInt16(rec, 24);
        if (used <= 0 || used > rec.Length) used = rec.Length;

        int pos = attrOffset;
        while (pos + 16 <= used)
        {
            uint type = BitConverter.ToUInt32(rec, pos);
            if (type == 0xFFFFFFFF) break;
            int length = (int)BitConverter.ToUInt32(rec, pos + 4);
            if (length < 16 || pos + length > rec.Length) break;
            bool nonResident = rec[pos + 8] != 0;
            int nameLen = rec[pos + 9];
            int nameOff = BitConverter.ToUInt16(rec, pos + 10);
            ushort attrFlags = BitConverter.ToUInt16(rec, pos + 12);
            string attrName = "";
            if (nameLen > 0 && pos + nameOff + nameLen * 2 <= pos + length)
                attrName = Encoding.Unicode.GetString(rec, pos + nameOff, nameLen * 2);

            if (type == 0x30 && !nonResident) // $FILE_NAME
            {
                int valueLen = (int)BitConverter.ToUInt32(rec, pos + 16);
                int valueOff = BitConverter.ToUInt16(rec, pos + 20);
                int v = pos + valueOff;
                if (valueLen >= 66 && v + valueLen <= rec.Length)
                {
                    long parent = BitConverter.ToInt64(rec, v) & 0x0000FFFFFFFFFFFFL;
                    long modified = BitConverter.ToInt64(rec, v + 16);
                    int fileNameLen = rec[v + 64];
                    int ns = rec[v + 65];
                    if (v + 66 + fileNameLen * 2 <= v + valueLen)
                    {
                        string name = Encoding.Unicode.GetString(
                            rec, v + 66, fileNameLen * 2);
                        result.Names.Add(new RawName
                        {
                            ParentId = parent,
                            Name = name,
                            Namespace = ns,
                        });
                        if (modified > 0)
                        {
                            try
                            {
                                result.ModifiedUtc = DateTime.FromFileTimeUtc(modified);
                            }
                            catch { /* bogus timestamp stays default */ }
                        }
                    }
                }
            }
            else if (type == 0x80) // $DATA
            {
                var data = new RawData
                {
                    StreamName = attrName,
                    Resident = !nonResident,
                    Compressed = (attrFlags & 0x0001) != 0,
                    Encrypted = (attrFlags & 0x4000) != 0,
                    Sparse = (attrFlags & 0x8000) != 0,
                };
                if (nonResident)
                {
                    data.Logical = BitConverter.ToInt64(rec, pos + 48);
                    // Allocated from data runs, not header: sparse system
                    // streams ($BadClus, $UsnJrnl) carry header allocated
                    // near volume size. Non-hole runs are real clusters.
                    // Per-extent: IndexBuilder sums extents.
                    int runOff = BitConverter.ToUInt16(rec, pos + 32);
                    long runClusters = 0;
                    bool sawRun = false;
                    if (runOff > 0 && pos + runOff < pos + length)
                    {
                        foreach (DataRun run in DecodeDataRuns(
                                     rec, pos + runOff, pos + length))
                        {
                            sawRun = true;
                            if (run.Lcn >= 0) runClusters += run.LengthClusters;
                        }
                    }
                    data.Allocated = sawRun
                        ? runClusters * clusterSize
                        : BitConverter.ToInt64(rec, pos + 40);
                }
                else
                {
                    data.Logical = BitConverter.ToUInt32(rec, pos + 16);
                    data.Allocated = 0; // resident: no clusters of its own
                }
                result.Data.Add(data);
            }
            pos += length;
        }
        return result;
    }

    // Extract the unnamed $DATA runlist from a raw record (used for $MFT).
    public static List<DataRun> ExtractDataRuns(byte[] raw, int bytesPerSector)
    {
        var runs = new List<DataRun>();
        if (raw.Length < 48 || raw[0] != (byte)'F') return runs;
        byte[] rec = (byte[])raw.Clone();
        if (!ApplyFixup(rec, bytesPerSector)) return runs;
        int pos = BitConverter.ToUInt16(rec, 20);
        int used = BitConverter.ToUInt16(rec, 24);
        if (used <= 0 || used > rec.Length) used = rec.Length;
        while (pos + 16 <= used)
        {
            uint type = BitConverter.ToUInt32(rec, pos);
            if (type == 0xFFFFFFFF) break;
            int length = (int)BitConverter.ToUInt32(rec, pos + 4);
            if (length < 16 || pos + length > rec.Length) break;
            bool nonResident = rec[pos + 8] != 0;
            int nameLen = rec[pos + 9];
            if (type == 0x80 && nonResident && nameLen == 0)
            {
                int runOff = BitConverter.ToUInt16(rec, pos + 32);
                runs.AddRange(DecodeDataRuns(rec, pos + runOff, pos + length));
            }
            pos += length;
        }
        return runs;
    }

    // NTFS data-run list: header byte = (offsetBytes << 4) | lengthBytes,
    // length unsigned LE, offset signed LE delta from previous LCN.
    // Offset size 0 = sparse hole.
    public static List<DataRun> DecodeDataRuns(byte[] buffer, int offset, int end)
    {
        var runs = new List<DataRun>();
        long lcn = 0;
        int pos = offset;
        while (pos < end)
        {
            byte header = buffer[pos++];
            if (header == 0) break;
            int lenBytes = header & 0x0F;
            int offBytes = (header >> 4) & 0x0F;
            if (lenBytes == 0 || pos + lenBytes + offBytes > end) break;
            long length = 0;
            for (int i = lenBytes - 1; i >= 0; i--)
                length = (length << 8) | buffer[pos + i];
            pos += lenBytes;
            if (offBytes == 0)
            {
                runs.Add(new DataRun(-1, length));
                continue;
            }
            long delta = 0;
            for (int i = offBytes - 1; i >= 0; i--)
                delta = (delta << 8) | buffer[pos + i];
            if ((buffer[pos + offBytes - 1] & 0x80) != 0)
                delta -= 1L << (offBytes * 8);
            pos += offBytes;
            lcn += delta;
            runs.Add(new DataRun(lcn, length));
        }
        return runs;
    }

    // Update sequence array: last 2 bytes of each sector must match the
    // sequence number and are replaced by the saved originals.
    public static bool ApplyFixup(byte[] rec, int bytesPerSector)
    {
        if (bytesPerSector <= 0 || rec.Length % bytesPerSector != 0) return false;
        int usaOffset = BitConverter.ToUInt16(rec, 4);
        int usaCount = BitConverter.ToUInt16(rec, 6);
        int sectors = rec.Length / bytesPerSector;
        if (usaCount != sectors + 1) return false;
        if (usaOffset + usaCount * 2 > rec.Length) return false;
        ushort seq = BitConverter.ToUInt16(rec, usaOffset);
        for (int i = 0; i < sectors; i++)
        {
            int tail = (i + 1) * bytesPerSector - 2;
            if (BitConverter.ToUInt16(rec, tail) != seq) return false;
            ushort original = BitConverter.ToUInt16(rec, usaOffset + 2 + i * 2);
            rec[tail] = (byte)(original & 0xFF);
            rec[tail + 1] = (byte)(original >> 8);
        }
        return true;
    }
}
