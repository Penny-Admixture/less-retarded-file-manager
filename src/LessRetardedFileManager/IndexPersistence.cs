using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LessRetardedFileManager;

// Build 6 (Penny 2026-12-26): the MFT index persists per drive
// in LOCALAPPDATA so relaunch is instant, then the NTFS USN
// journal differential catches it up. Compact versioned binary,
// SHA-256 trailer, atomic tmp-then-move write. Paths, children,
// and rollups are NOT stored; IndexBuilder.RebuildTree derives
// them from Id/ParentId/Name on load.
public sealed class IndexMeta
{
    public string Drive = "";
    public DateTime SavedUtc;
    public DateTime LastRefreshUtc;
    public ulong JournalId;
    public long NextUsn;
    // scan | cache | differential | journal-wrap-rescan |
    // cache-usn-unavailable
    public string Source = "scan";
    public string Note = "";
    public long LastDeltaCreated;
    public long LastDeltaDeleted;
    public long LastDeltaRenamed;
    public long LastDeltaResized;

    public TimeSpan Age(DateTime nowUtc) =>
        nowUtc > SavedUtc ? nowUtc - SavedUtc : TimeSpan.Zero;

    // Stale = showing a cached index that has not been
    // differential-refreshed recently (or ever this run).
    public bool IsStale(DateTime nowUtc) =>
        Source.StartsWith("cache", StringComparison.Ordinal) &&
        (LastRefreshUtc == default ||
         nowUtc - LastRefreshUtc > TimeSpan.FromMinutes(15));

    public static string FormatAge(TimeSpan age)
    {
        if (age.TotalSeconds < 90) return "just now";
        if (age.TotalMinutes < 90)
            return ((int)Math.Round(age.TotalMinutes)) + "m old";
        if (age.TotalHours < 48)
            return age.TotalHours.ToString("0.0") + "h old";
        return age.TotalDays.ToString("0.0") + "d old";
    }

    public string StatusLine(DateTime nowUtc)
    {
        string age = FormatAge(Age(nowUtc));
        string line;
        switch (Source)
        {
            case "cache":
                line = "index: cached, " + age + ", catching up...";
                break;
            case "cache-usn-unavailable":
                line = "index: cached, " + age +
                       " (USN unavailable, may be stale)";
                break;
            case "differential":
                line = "index: cached " + age + " + USN delta (+" +
                       LastDeltaCreated + " -" + LastDeltaDeleted +
                       " ~" + (LastDeltaRenamed + LastDeltaResized) + ")";
                break;
            case "journal-wrap-rescan":
                line = "index: USN journal wrapped, full rescan done";
                break;
            default:
                line = "index: fresh scan, " + age;
                break;
        }
        if (Note.Length > 0) line += "\n" + Note;
        return line;
    }
}

public sealed class PersistedIndex
{
    public SearchIndex Index = new SearchIndex();
    public ScanStats Stats = new ScanStats();
    public IndexMeta Meta = new IndexMeta();
}

public static class IndexPersistence
{
    private static readonly byte[] Magic =
        Encoding.ASCII.GetBytes("LRFIDX01");
    private const int FormatVersion = 1;
    private const int HashBytes = 32;

    public static string FilePath(string dir, string drive) =>
        Path.Combine(dir, "index-" +
            IndexStore.NormalizeDrive(drive) + ".bin");

    public static void Save(string dir, SearchIndex index,
        ScanStats stats, IndexMeta meta)
    {
        Directory.CreateDirectory(dir);
        string path = FilePath(dir, index.Drive);
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create,
                   FileAccess.Write, FileShare.None, 1 << 20))
        using (var w = new BinaryWriter(fs, Encoding.UTF8))
        {
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write(index.Drive);
            w.Write(meta.SavedUtc.Ticks);
            w.Write(meta.JournalId);
            w.Write(meta.NextUsn);
            // Scan stats, so the rail/headline survive relaunch.
            w.Write(stats.RecordsRead);
            w.Write(stats.RecordsInUse);
            w.Write(stats.MftBytesRead);
            w.Write(stats.MftLogicalBytes);
            w.Write(stats.RecordSize);
            w.Write(stats.ClusterSize);
            w.Write(stats.ScanMs);
            w.Write(stats.IndexMs);
            w.Write(stats.VolumeLabel ?? "");
            w.Write(stats.VolumeTotalBytes);
            w.Write(stats.VolumeFreeBytes);
            w.Write(index.Entries.Count);
            foreach (Entry e in index.Entries)
            {
                w.Write(e.Id);
                w.Write(e.ParentId);
                byte flags = 0;
                if (e.IsDirectory) flags |= 1;
                if (e.Sparse) flags |= 2;
                if (e.Compressed) flags |= 4;
                w.Write(flags);
                w.Write(e.Allocated);
                w.Write(e.Logical);
                w.Write(e.ModifiedUtc.Ticks);
                w.Write(e.LinkCount);
                w.Write(e.NameCount);
                w.Write(e.Name ?? "");
                w.Write(e.Streams ?? "");
            }
            w.Flush();
        }
        byte[] hash;
        using (var fs = File.OpenRead(tmp))
        using (var sha = SHA256.Create())
            hash = sha.ComputeHash(fs);
        using (var fs = new FileStream(tmp, FileMode.Append,
                   FileAccess.Write, FileShare.None))
            fs.Write(hash, 0, hash.Length);
        File.Move(tmp, path, overwrite: true);
    }

    // Returns null on missing/corrupt/version-mismatch file.
    // Never throws for a bad cache: caller falls back to scan.
    public static PersistedIndex? TryLoad(string dir, string drive)
    {
        string path = FilePath(dir, drive);
        try
        {
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length < Magic.Length + HashBytes + 16)
                return null;
            long payloadLen = info.Length - HashBytes;
            byte[] storedHash = new byte[HashBytes];
            using (var fs = File.OpenRead(path))
            {
                fs.Position = payloadLen;
                if (fs.Read(storedHash, 0, HashBytes) != HashBytes)
                    return null;
            }
            byte[] actualHash;
            using (var fs = File.OpenRead(path))
            using (var sha = SHA256.Create())
            using (var limited = new LimitedStream(fs, payloadLen))
                actualHash = sha.ComputeHash(limited);
            if (!CryptographicOperations.FixedTimeEquals(
                    storedHash, actualHash))
                return null;

            using var stream = new FileStream(path, FileMode.Open,
                FileAccess.Read, FileShare.Read, 1 << 20);
            using var r = new BinaryReader(
                new LimitedStream(stream, payloadLen), Encoding.UTF8);
            byte[] magic = r.ReadBytes(Magic.Length);
            for (int i = 0; i < Magic.Length; i++)
                if (magic[i] != Magic[i]) return null;
            if (r.ReadInt32() != FormatVersion) return null;
            string savedDrive = r.ReadString();
            if (!string.Equals(savedDrive,
                    IndexStore.NormalizeDrive(drive),
                    StringComparison.OrdinalIgnoreCase))
                return null;
            var meta = new IndexMeta
            {
                Drive = savedDrive,
                SavedUtc = new DateTime(r.ReadInt64(),
                    DateTimeKind.Utc),
                JournalId = r.ReadUInt64(),
                NextUsn = r.ReadInt64(),
                Source = "cache",
            };
            var stats = new ScanStats
            {
                Drive = savedDrive,
                RecordsRead = r.ReadInt64(),
                RecordsInUse = r.ReadInt64(),
                MftBytesRead = r.ReadInt64(),
                MftLogicalBytes = r.ReadInt64(),
                RecordSize = r.ReadInt32(),
                ClusterSize = r.ReadInt32(),
                ScanMs = r.ReadDouble(),
                IndexMs = r.ReadDouble(),
                VolumeLabel = r.ReadString(),
                VolumeTotalBytes = r.ReadInt64(),
                VolumeFreeBytes = r.ReadInt64(),
            };
            int count = r.ReadInt32();
            if (count < 0 || count > 200_000_000) return null;
            var index = new SearchIndex { Drive = savedDrive };
            index.Entries.Capacity = count;
            for (int i = 0; i < count; i++)
            {
                long id = r.ReadInt64();
                long parent = r.ReadInt64();
                byte flags = r.ReadByte();
                var e = new Entry
                {
                    Id = id,
                    ParentId = parent,
                    IsDirectory = (flags & 1) != 0,
                    Sparse = (flags & 2) != 0,
                    Compressed = (flags & 4) != 0,
                    Allocated = r.ReadInt64(),
                    Logical = r.ReadInt64(),
                    ModifiedUtc = new DateTime(r.ReadInt64(),
                        DateTimeKind.Utc),
                    LinkCount = r.ReadInt32(),
                    NameCount = r.ReadInt32(),
                    Name = r.ReadString(),
                    Streams = r.ReadString(),
                };
                index.Entries.Add(e);
            }
            IndexBuilder.RebuildTree(index);
            return new PersistedIndex
            {
                Index = index,
                Stats = stats,
                Meta = meta,
            };
        }
        catch
        {
            return null; // bad cache = rescan, never a crash
        }
    }

    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;
        public LimitedStream(Stream inner, long length)
        {
            _inner = inner;
            _remaining = length;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _remaining;
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            int want = (int)Math.Min(count, _remaining);
            int got = _inner.Read(buffer, offset, want);
            _remaining -= got;
            return got;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();
        public override void SetLength(long value) =>
            throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
