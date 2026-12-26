using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace LessRetardedFileManager;

// One MFT index per drive, shared by every tab type: Quad
// panes, Search, and TreeSize all read the same in-RAM index.
// Scanning a drive once makes every tab instant; a second tab
// never rescans. Concurrent scan requests for one drive join
// the same in-flight scan.
//
// Build 6 (Penny 2026-12-26): the index persists per drive in
// LOCALAPPDATA. Relaunch loads it instantly, then the NTFS USN
// journal differential (creates/deletes/renames/resizes since
// the saved journal position) catches it up. Journal wrapped /
// reset / missing position = automatic full MFT rescan, said
// out loud in the rail. Live refresh re-reads the delta on a
// timer and on window focus.
public static class IndexStore
{
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, (SearchIndex Index, ScanStats Stats)> Ready =
        new Dictionary<string, (SearchIndex, ScanStats)>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, IndexMeta> Metas =
        new Dictionary<string, IndexMeta>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<(SearchIndex, ScanStats)>> InFlight =
        new Dictionary<string, Task<(SearchIndex, ScanStats)>>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<bool>> RefreshInFlight =
        new Dictionary<string, Task<bool>>(StringComparer.OrdinalIgnoreCase);

    // Test seams.
    public static Func<string, Action<long>?, (SearchIndex, ScanStats)>? ScannerOverride;
    public static string? PersistenceDirOverride;
    public static Func<string, UsnJournalData>? JournalOverride;
    public static Func<string, ulong, long,
        (List<UsnRecord> Records, long NextUsn)>? DeltaOverride;
    public static Func<Entry, (long Allocated, long Logical,
        DateTime ModifiedUtc)?>? SizeProbeOverride;
    public static Func<List<string>>? DriveListOverride;

    public static event Action<string>? IndexReady;

    private static string PersistenceDir =>
        PersistenceDirOverride ?? AppPaths.IndexDir;

    // Synthetic scanner with no cache dir set = pure in-RAM
    // (existing tests). A cache dir set = full Build 6 path.
    private static bool PersistenceActive =>
        ScannerOverride == null || PersistenceDirOverride != null;

    public static string NormalizeDrive(string? drive)
    {
        string d = (drive ?? "C").Trim().TrimEnd(':', '\\').ToUpperInvariant();
        return d.Length == 0 ? "C" : d;
    }

    public static bool TryGet(string drive, out SearchIndex? index, out ScanStats? stats)
    {
        lock (Gate)
        {
            if (Ready.TryGetValue(NormalizeDrive(drive), out var hit))
            {
                index = hit.Index;
                stats = hit.Stats;
                return true;
            }
        }
        index = null;
        stats = null;
        return false;
    }

    public static bool IsReady(string drive) => TryGet(drive, out _, out _);

    public static IndexMeta? TryGetMeta(string drive)
    {
        lock (Gate)
        {
            return Metas.TryGetValue(NormalizeDrive(drive),
                out IndexMeta? meta) ? meta : null;
        }
    }

    // Register an already-built index (tests).
    public static void Register(string drive, SearchIndex index, ScanStats stats)
    {
        string key = NormalizeDrive(drive);
        lock (Gate)
        {
            Ready[key] = (index, stats);
            Metas[key] = new IndexMeta
            {
                Drive = key,
                SavedUtc = DateTime.UtcNow,
                Source = "scan",
            };
        }
        IndexReady?.Invoke(key);
    }

    private static void Publish(string key, SearchIndex index,
        ScanStats stats, IndexMeta meta)
    {
        lock (Gate)
        {
            Ready[key] = (index, stats);
            Metas[key] = meta;
        }
        IndexReady?.Invoke(key);
    }

    private static UsnJournalData QueryJournal(string key) =>
        JournalOverride != null
            ? JournalOverride(key)
            : UsnJournal.Query(key);

    private static (List<UsnRecord>, long) ReadDelta(string key,
        ulong journalId, long startUsn) =>
        DeltaOverride != null
            ? DeltaOverride(key, journalId, startUsn)
            : UsnJournal.ReadDelta(key, journalId, startUsn);

    private static void Persist(string key, SearchIndex index,
        ScanStats stats, IndexMeta meta)
    {
        if (!PersistenceActive) return;
        try
        {
            meta.SavedUtc = DateTime.UtcNow;
            IndexPersistence.Save(PersistenceDir, index, stats, meta);
        }
        catch
        {
            meta.Note = "index cache write failed";
        }
    }

    // Full MFT scan. Journal position is captured BEFORE the
    // scan, then the delta since then is applied, so changes
    // made during the scan are not lost.
    private static (SearchIndex, ScanStats, IndexMeta) FullScan(
        string key, Action<long>? progress, string source,
        string note)
    {
        UsnJournalData? before = null;
        if (PersistenceActive)
        {
            try { before = QueryJournal(key); }
            catch { before = null; }
        }
        SearchIndex index;
        ScanStats stats;
        if (ScannerOverride != null)
        {
            (index, stats) = ScannerOverride(key, progress);
        }
        else
        {
            var scanner = new MftScanner();
            index = scanner.Scan(key, progress);
            stats = scanner.Stats;
        }
        var meta = new IndexMeta
        {
            Drive = key,
            SavedUtc = DateTime.UtcNow,
            LastRefreshUtc = DateTime.UtcNow,
            Source = source,
            Note = note,
        };
        if (before != null)
        {
            meta.JournalId = before.JournalId;
            meta.NextUsn = before.NextUsn;
            try
            {
                var (records, next) = ReadDelta(key,
                    before.JournalId, before.NextUsn);
                if (records.Count > 0)
                    UsnJournal.ApplyDelta(index, records,
                        SizeProbeOverride);
                meta.NextUsn = next;
            }
            catch
            {
                // Position stays at pre-scan; next refresh
                // replays from there, nothing is lost.
            }
        }
        Persist(key, index, stats, meta);
        return (index, stats, meta);
    }

    // Differential catch-up. Returns false when a full rescan
    // is required (journal wrapped/reset).
    private static bool TryDifferential(string key,
        SearchIndex index, ScanStats stats, IndexMeta meta,
        out string? wrapReason)
    {
        wrapReason = null;
        UsnJournalData current;
        try
        {
            current = QueryJournal(key);
        }
        catch (Exception ex)
        {
            meta.Source = "cache-usn-unavailable";
            meta.Note = ex.Message;
            return true; // keep cached index, flagged stale
        }
        wrapReason = UsnJournal.Validate(meta.JournalId,
            meta.NextUsn, current);
        if (wrapReason != null) return false;
        try
        {
            var (records, next) = ReadDelta(key, meta.JournalId,
                meta.NextUsn);
            UsnDeltaResult delta = UsnJournal.ApplyDelta(
                index, records, SizeProbeOverride);
            meta.NextUsn = next;
            meta.LastDeltaCreated = delta.Created;
            meta.LastDeltaDeleted = delta.Deleted;
            meta.LastDeltaRenamed = delta.Renamed;
            meta.LastDeltaResized = delta.Resized;
            meta.LastRefreshUtc = DateTime.UtcNow;
            if (meta.Source.StartsWith("cache",
                    StringComparison.Ordinal))
                meta.Source = "differential";
            meta.Note = "";
            Persist(key, index, stats, meta);
            return true;
        }
        catch (Exception ex)
        {
            meta.Source = "cache-usn-unavailable";
            meta.Note = ex.Message;
            return true;
        }
    }

    public static Task<(SearchIndex Index, ScanStats Stats)> ScanAsync(
        string drive, Action<long>? progress = null,
        bool forceRescan = false)
    {
        string key = NormalizeDrive(drive);
        lock (Gate)
        {
            if (!forceRescan && Ready.TryGetValue(key, out var hit))
                return Task.FromResult(hit);
            if (InFlight.TryGetValue(key, out var pending))
                return pending;
            Task<(SearchIndex, ScanStats)> task = Task.Run(() =>
            {
                try
                {
                    return LoadOrScan(key, progress, forceRescan);
                }
                finally
                {
                    lock (Gate) InFlight.Remove(key);
                }
            });
            InFlight[key] = task;
            return task;
        }
    }

    private static (SearchIndex, ScanStats) LoadOrScan(string key,
        Action<long>? progress, bool forceRescan)
    {
        if (!forceRescan && PersistenceActive)
        {
            PersistedIndex? cached = IndexPersistence.TryLoad(
                PersistenceDir, key);
            if (cached != null)
            {
                // Instant: publish cached first so every tab
                // lights up, then catch up differentially.
                Publish(key, cached.Index, cached.Stats,
                    cached.Meta);
                if (TryDifferential(key, cached.Index,
                        cached.Stats, cached.Meta,
                        out string? wrapReason))
                {
                    Publish(key, cached.Index, cached.Stats,
                        cached.Meta);
                    return (cached.Index, cached.Stats);
                }
                var wrapped = FullScan(key, progress,
                    "journal-wrap-rescan",
                    "USN journal " + wrapReason +
                    "; full MFT rescan done.");
                Publish(key, wrapped.Item1, wrapped.Item2,
                    wrapped.Item3);
                return (wrapped.Item1, wrapped.Item2);
            }
        }
        var fresh = FullScan(key, progress, "scan",
            forceRescan ? "forced full rescan" : "");
        Publish(key, fresh.Item1, fresh.Item2, fresh.Item3);
        return (fresh.Item1, fresh.Item2);
    }

    // Live differential refresh (timer + window focus). Cheap
    // when nothing changed: one journal read, zero records.
    public static Task<bool> RefreshAsync(string drive)
    {
        string key = NormalizeDrive(drive);
        lock (Gate)
        {
            if (RefreshInFlight.TryGetValue(key, out var pending))
                return pending;
            if (!Ready.TryGetValue(key, out var hit) ||
                !Metas.TryGetValue(key, out IndexMeta? meta))
                return Task.FromResult(false);
            SearchIndex index = hit.Index;
            ScanStats stats = hit.Stats;
            IndexMeta capturedMeta = meta;
            Task<bool> task = Task.Run(() =>
            {
                try
                {
                    if (!PersistenceActive) return false;
                    bool ok = TryDifferential(key, index, stats,
                        capturedMeta, out string? wrapReason);
                    if (!ok)
                    {
                        var fresh = FullScan(key, null,
                            "journal-wrap-rescan",
                            "USN journal " + wrapReason +
                            "; full MFT rescan done.");
                        Publish(key, fresh.Item1, fresh.Item2,
                            fresh.Item3);
                        return true;
                    }
                    Publish(key, index, stats, capturedMeta);
                    return true;
                }
                catch
                {
                    return false;
                }
                finally
                {
                    lock (Gate) RefreshInFlight.Remove(key);
                }
            });
            RefreshInFlight[key] = task;
            return task;
        }
    }

    // Build 8 ALL / entire computer: fixed NTFS drives, each
    // with its own persisted index + USN delta. Missing drives
    // scan (cache-first), ready drives refresh differentially.
    public static List<string> ListDrives()
    {
        if (DriveListOverride != null) return DriveListOverride();
        var drives = new List<string>();
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady &&
                    d.DriveFormat.Equals("NTFS",
                        StringComparison.OrdinalIgnoreCase))
                    drives.Add(d.Name.Substring(0, 1)
                        .ToUpperInvariant());
            }
            catch { }
        }
        if (drives.Count == 0) drives.Add("C");
        drives.Sort();
        return drives;
    }

    public static List<(string Drive, SearchIndex Index,
        ScanStats Stats)> ReadyIndexes()
    {
        var ready = new List<(string, SearchIndex, ScanStats)>();
        lock (Gate)
        {
            foreach (string drive in ListDrives())
                if (Ready.TryGetValue(drive, out var hit))
                    ready.Add((drive, hit.Index, hit.Stats));
        }
        return ready;
    }

    public static bool AllReady()
    {
        foreach (string drive in ListDrives())
            if (!IsReady(drive)) return false;
        return true;
    }

    // Scan/load every drive (sequential: one MFT at a time).
    // Per-drive failures are collected, not fatal to the rest.
    public static async Task<List<string>> ScanAllAsync(
        Action<string, long>? progress = null,
        bool forceRescan = false)
    {
        var failures = new List<string>();
        foreach (string drive in ListDrives())
        {
            try
            {
                await ScanAsync(drive,
                    n => progress?.Invoke(drive, n), forceRescan);
            }
            catch (Exception ex)
            {
                failures.Add(drive + ": " + ex.Message);
            }
        }
        return failures;
    }

    public static async Task RefreshAllAsync()
    {
        foreach (string drive in ListDrives())
            if (IsReady(drive))
                await RefreshAsync(drive);
    }

    public static void ClearForTests()
    {
        lock (Gate)
        {
            Ready.Clear();
            Metas.Clear();
            InFlight.Clear();
            RefreshInFlight.Clear();
        }
        ScannerOverride = null;
        PersistenceDirOverride = null;
        JournalOverride = null;
        DeltaOverride = null;
        SizeProbeOverride = null;
        DriveListOverride = null;
    }
}

// File-types breakdown for the TreeSize tab: per extension,
// file count and allocated bytes, biggest first.
public sealed class FileTypeStat
{
    public string Extension = "";
    public long Count;
    public long Allocated;
    public long Logical;
}

public static class IndexAnalytics
{
    public static List<FileTypeStat> FileTypes(SearchIndex index, int limit = 200)
    {
        var byExt = new Dictionary<string, FileTypeStat>(StringComparer.OrdinalIgnoreCase);
        foreach (Entry e in index.Entries)
        {
            if (e.IsDirectory) continue;
            string ext = e.Extension.Length == 0 ? "(none)" : e.Extension;
            if (!byExt.TryGetValue(ext, out FileTypeStat? stat))
            {
                stat = new FileTypeStat { Extension = ext };
                byExt[ext] = stat;
            }
            stat.Count++;
            stat.Allocated += e.Allocated;
            stat.Logical += e.Logical;
        }
        var list = new List<FileTypeStat>(byExt.Values);
        list.Sort((a, b) => b.Allocated.CompareTo(a.Allocated));
        if (list.Count > limit) list.RemoveRange(limit, list.Count - limit);
        return list;
    }
}
