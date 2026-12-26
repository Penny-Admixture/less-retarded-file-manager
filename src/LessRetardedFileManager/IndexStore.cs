using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace LessRetardedFileManager;

// One MFT index per drive, shared by every tab type: Quad
// panes, Search, and TreeSize all read the same in-RAM index.
// Scanning a drive once makes every tab instant; a second tab
// never rescans. Concurrent scan requests for one drive join
// the same in-flight scan.
public static class IndexStore
{
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, (SearchIndex Index, ScanStats Stats)> Ready =
        new Dictionary<string, (SearchIndex, ScanStats)>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Task<(SearchIndex, ScanStats)>> InFlight =
        new Dictionary<string, Task<(SearchIndex, ScanStats)>>(StringComparer.OrdinalIgnoreCase);

    // Test seam: replace the real MFT scan with a synthetic one.
    public static Func<string, Action<long>?, (SearchIndex, ScanStats)>? ScannerOverride;

    public static event Action<string>? IndexReady;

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

    // Register an already-built index (tests, future USN refresh).
    public static void Register(string drive, SearchIndex index, ScanStats stats)
    {
        string key = NormalizeDrive(drive);
        lock (Gate) Ready[key] = (index, stats);
        IndexReady?.Invoke(key);
    }

    public static Task<(SearchIndex Index, ScanStats Stats)> ScanAsync(
        string drive, Action<long>? progress = null)
    {
        string key = NormalizeDrive(drive);
        lock (Gate)
        {
            if (Ready.TryGetValue(key, out var hit))
                return Task.FromResult(hit);
            if (InFlight.TryGetValue(key, out var pending))
                return pending;
            Task<(SearchIndex, ScanStats)> task = Task.Run(() =>
            {
                (SearchIndex index, ScanStats stats) result;
                if (ScannerOverride != null)
                {
                    result = ScannerOverride(key, progress);
                }
                else
                {
                    var scanner = new MftScanner();
                    SearchIndex index = scanner.Scan(key, progress);
                    result = (index, scanner.Stats);
                }
                lock (Gate)
                {
                    Ready[key] = result;
                    InFlight.Remove(key);
                }
                IndexReady?.Invoke(key);
                return result;
            });
            InFlight[key] = task;
            // A failed scan must not poison the drive forever.
            _ = task.ContinueWith(t =>
            {
                if (t.IsFaulted || t.IsCanceled)
                    lock (Gate) InFlight.Remove(key);
            }, TaskScheduler.Default);
            return task;
        }
    }

    public static void ClearForTests()
    {
        lock (Gate)
        {
            Ready.Clear();
            InFlight.Clear();
        }
        ScannerOverride = null;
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
