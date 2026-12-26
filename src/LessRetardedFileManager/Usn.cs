using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LessRetardedFileManager;

// NTFS USN change journal: the differential refresh. At scan
// time we store journal ID + next USN; on relaunch we read only
// the records since then and apply creates / deletes / renames /
// size changes to the persisted index. If the journal wrapped
// (our USN fell off the back), reset, or changed ID, the caller
// falls back to a full MFT rescan and says so in the UI.
public sealed class UsnJournalData
{
    public ulong JournalId;
    public long FirstUsn;
    public long NextUsn;
    public long LowestValidUsn;
    public long MaxUsn;
}

public sealed class UsnRecord
{
    public long Id;        // MFT record number (low 48 bits)
    public long ParentId;
    public long Usn;
    public uint Reason;
    public uint FileAttributes;
    public string Name = "";
    public bool IsDirectory =>
        (FileAttributes & 0x10) != 0; // FILE_ATTRIBUTE_DIRECTORY
}

public static class UsnReason
{
    public const uint DataOverwrite = 0x00000001;
    public const uint DataExtend = 0x00000002;
    public const uint DataTruncation = 0x00000004;
    public const uint FileCreate = 0x00000100;
    public const uint FileDelete = 0x00000200;
    public const uint RenameOldName = 0x00001000;
    public const uint RenameNewName = 0x00002000;
    public const uint Close = 0x80000000;
    public const uint All =
        DataOverwrite | DataExtend | DataTruncation |
        FileCreate | FileDelete | RenameOldName | RenameNewName;
}

public sealed class UsnDeltaResult
{
    public long Created;
    public long Deleted;
    public long Renamed;
    public long Resized;
    public long NextUsn;
}

public static class UsnJournal
{
    private const uint FsctlQueryUsnJournal = 0x000900F4;
    private const uint FsctlReadUsnJournal = 0x000900BB;
    private const uint GenericRead = 0x80000000;
    private const uint ShareReadWrite = 0x00000001 | 0x00000002;
    private const uint OpenExisting = 3;
    private const long IdMask = 0x0000FFFFFFFFFFFFL;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode,
        IntPtr security, uint creationDisposition, uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint controlCode,
        byte[]? inBuffer, int inBufferSize,
        byte[] outBuffer, int outBufferSize,
        out int bytesReturned, IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern uint GetCompressedFileSize(
        string fileName, out uint fileSizeHigh);

    private static SafeFileHandle OpenVolume(string drive)
    {
        string path = "\\\\.\\" +
            IndexStore.NormalizeDrive(drive) + ":";
        SafeFileHandle handle = CreateFile(path, GenericRead,
            ShareReadWrite, IntPtr.Zero, OpenExisting, 0,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException("Cannot open volume " + path +
                " for USN journal (Win32 error " + err + ").");
        }
        return handle;
    }

    public static UsnJournalData Query(string drive)
    {
        using SafeFileHandle handle = OpenVolume(drive);
        var buffer = new byte[56];
        if (!DeviceIoControl(handle, FsctlQueryUsnJournal,
                null, 0, buffer, buffer.Length,
                out int returned, IntPtr.Zero) || returned < 40)
        {
            int err = Marshal.GetLastWin32Error();
            throw new IOException(
                "USN journal query failed (Win32 error " + err +
                "). Journal may be disabled on " + drive + ":.");
        }
        return new UsnJournalData
        {
            JournalId = BitConverter.ToUInt64(buffer, 0),
            FirstUsn = BitConverter.ToInt64(buffer, 8),
            NextUsn = BitConverter.ToInt64(buffer, 16),
            LowestValidUsn = BitConverter.ToInt64(buffer, 24),
            MaxUsn = BitConverter.ToInt64(buffer, 32),
        };
    }

    // Null = differential is safe. Non-null = why a full rescan
    // is required (wrapped / reset / different journal).
    public static string? Validate(ulong storedJournalId,
        long storedNextUsn, UsnJournalData current)
    {
        if (storedJournalId == 0 || storedNextUsn == 0)
            return "no journal position stored";
        if (storedJournalId != current.JournalId)
            return "journal ID changed (journal was reset)";
        if (storedNextUsn < current.FirstUsn ||
            storedNextUsn < current.LowestValidUsn)
            return "journal wrapped past the saved position";
        if (storedNextUsn > current.NextUsn)
            return "saved USN is ahead of the journal";
        return null;
    }

    // Read every record from startUsn up to the journal's
    // current next USN. Returns records + new next USN.
    public static (List<UsnRecord> Records, long NextUsn) ReadDelta(
        string drive, ulong journalId, long startUsn)
    {
        using SafeFileHandle handle = OpenVolume(drive);
        var all = new List<UsnRecord>();
        long cursor = startUsn;
        var outBuffer = new byte[1 << 20];
        while (true)
        {
            // READ_USN_JOURNAL_DATA_V0
            var input = new byte[48];
            BitConverter.GetBytes(cursor).CopyTo(input, 0);
            BitConverter.GetBytes(UsnReason.All).CopyTo(input, 8);
            BitConverter.GetBytes(0u).CopyTo(input, 12); // returnOnlyOnClose
            BitConverter.GetBytes(0L).CopyTo(input, 16); // timeout
            BitConverter.GetBytes(0L).CopyTo(input, 24); // bytesToWaitFor
            BitConverter.GetBytes(journalId).CopyTo(input, 32);
            if (!DeviceIoControl(handle, FsctlReadUsnJournal,
                    input, input.Length, outBuffer, outBuffer.Length,
                    out int returned, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                throw new IOException(
                    "USN journal read failed (Win32 error " + err + ").");
            }
            if (returned < 8) break;
            long next = BitConverter.ToInt64(outBuffer, 0);
            List<UsnRecord> batch =
                ParseRecords(outBuffer, 8, returned);
            all.AddRange(batch);
            if (next <= cursor || batch.Count == 0)
            {
                cursor = Math.Max(cursor, next);
                break;
            }
            cursor = next;
        }
        return (all, cursor);
    }

    // Parse USN_RECORD_V2 entries. Pure, synthetic-testable.
    public static List<UsnRecord> ParseRecords(byte[] buffer,
        int offset, int end)
    {
        var records = new List<UsnRecord>();
        int pos = offset;
        while (pos + 60 <= end)
        {
            int length = (int)BitConverter.ToUInt32(buffer, pos);
            if (length < 60 || pos + length > end) break;
            ushort major = BitConverter.ToUInt16(buffer, pos + 4);
            if (major == 2)
            {
                int nameLen = BitConverter.ToUInt16(buffer, pos + 56);
                int nameOff = BitConverter.ToUInt16(buffer, pos + 58);
                string name = "";
                if (nameLen > 0 && pos + nameOff + nameLen <= pos + length)
                    name = Encoding.Unicode.GetString(
                        buffer, pos + nameOff, nameLen);
                records.Add(new UsnRecord
                {
                    Id = BitConverter.ToInt64(buffer, pos + 8) & IdMask,
                    ParentId =
                        BitConverter.ToInt64(buffer, pos + 16) & IdMask,
                    Usn = BitConverter.ToInt64(buffer, pos + 24),
                    Reason = BitConverter.ToUInt32(buffer, pos + 40),
                    FileAttributes =
                        BitConverter.ToUInt32(buffer, pos + 52),
                    Name = name,
                });
            }
            pos += length;
        }
        return records;
    }

    // Apply a delta batch to the index in place, rebuild the
    // tree, then probe sizes for created/resized files (USN
    // records carry no sizes). sizeProbe is injectable for
    // tests; production probes the real path.
    public static UsnDeltaResult ApplyDelta(SearchIndex index,
        List<UsnRecord> records,
        Func<Entry, (long Allocated, long Logical,
            DateTime ModifiedUtc)?>? sizeProbe = null)
    {
        var result = new UsnDeltaResult();
        var removed = new HashSet<long>();
        var needsSize = new HashSet<long>();

        foreach (UsnRecord rec in records)
        {
            if (rec.Id == 5) continue; // root never moves/dies
            bool delete = (rec.Reason & UsnReason.FileDelete) != 0;
            bool create = (rec.Reason & UsnReason.FileCreate) != 0;
            bool renameNew =
                (rec.Reason & UsnReason.RenameNewName) != 0;
            bool dataChange = (rec.Reason &
                (UsnReason.DataOverwrite | UsnReason.DataExtend |
                 UsnReason.DataTruncation)) != 0;

            if (delete)
            {
                if (index.ById.TryGetValue(rec.Id, out Entry? dead) &&
                    !removed.Contains(rec.Id))
                {
                    // Remove the subtree too: children of a
                    // deleted folder are gone even if their own
                    // delete records were coalesced away.
                    var stack = new Stack<Entry>();
                    stack.Push(dead);
                    while (stack.Count > 0)
                    {
                        Entry cur = stack.Pop();
                        if (removed.Add(cur.Id)) result.Deleted++;
                        foreach (Entry child in cur.Children)
                            stack.Push(child);
                    }
                }
                needsSize.Remove(rec.Id);
                continue;
            }

            if (create || renameNew)
            {
                removed.Remove(rec.Id);
                if (index.ById.TryGetValue(rec.Id, out Entry? existing))
                {
                    if (renameNew &&
                        (existing.Name != rec.Name ||
                         existing.ParentId != rec.ParentId))
                        result.Renamed++;
                    existing.Name = rec.Name;
                    existing.ParentId = rec.ParentId;
                    existing.IsDirectory = rec.IsDirectory;
                }
                else
                {
                    var entry = new Entry
                    {
                        Id = rec.Id,
                        Name = rec.Name,
                        ParentId = rec.ParentId,
                        IsDirectory = rec.IsDirectory,
                        LinkCount = 1,
                        NameCount = 1,
                    };
                    index.ById[rec.Id] = entry;
                    index.Entries.Add(entry);
                    result.Created++;
                }
                if (!rec.IsDirectory) needsSize.Add(rec.Id);
                continue;
            }

            // Rename-old alone: the matching rename-new in the
            // same batch does the work. Data change: resize.
            if (dataChange && index.ById.ContainsKey(rec.Id) &&
                !removed.Contains(rec.Id))
                needsSize.Add(rec.Id);
        }

        if (removed.Count > 0)
            index.Entries.RemoveAll(e => removed.Contains(e.Id));
        IndexBuilder.RebuildTree(index);

        if (needsSize.Count > 0)
        {
            Func<Entry, (long, long, DateTime)?> probe =
                sizeProbe ?? ProbeSize;
            foreach (long id in needsSize)
            {
                if (!index.ById.TryGetValue(id, out Entry? e) ||
                    e.IsDirectory)
                    continue;
                var sized = probe(e);
                if (sized.HasValue)
                {
                    if (e.Allocated != sized.Value.Item1 ||
                        e.Logical != sized.Value.Item2)
                        result.Resized++;
                    e.Allocated = sized.Value.Item1;
                    e.Logical = sized.Value.Item2;
                    if (sized.Value.Item3 != default)
                        e.ModifiedUtc = sized.Value.Item3;
                }
            }
            IndexBuilder.RebuildTree(index);
        }
        return result;
    }

    // Production size probe: logical from FileInfo, allocated
    // from GetCompressedFileSize (honest for sparse/compressed).
    public static (long Allocated, long Logical,
        DateTime ModifiedUtc)? ProbeSize(Entry entry)
    {
        try
        {
            var info = new FileInfo(entry.Path);
            if (!info.Exists) return null;
            long logical = info.Length;
            long allocated = logical;
            if (OperatingSystem.IsWindows())
            {
                uint low = GetCompressedFileSize(entry.Path,
                    out uint high);
                if (low != 0xFFFFFFFF || high != 0)
                    allocated = ((long)high << 32) | low;
            }
            return (allocated, logical, info.LastWriteTimeUtc);
        }
        catch
        {
            return null;
        }
    }
}
