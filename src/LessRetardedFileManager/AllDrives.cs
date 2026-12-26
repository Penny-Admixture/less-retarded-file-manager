using System;
using System.Collections.Generic;
using System.Linq;

namespace LessRetardedFileManager;

// Build 8 (Penny 2026-12-26 03:15 EST): ALL / entire computer.
// Every drive dropdown gets an ALL option. Search runs across
// every drive's persisted index + USN delta (missing drives
// scan), TreeSize gets an all-drives view, quad panes stay
// per-drive paths. Entry paths already carry their drive
// letter, so merged results show which drive each hit is on.
// Pure merge logic, no WinForms, tests cover it headless.
public static class AllDrives
{
    public const string Key = "ALL";

    public static bool IsAll(string? drive) =>
        string.Equals((drive ?? "").Trim().TrimEnd(':', '\\'),
            Key, StringComparison.OrdinalIgnoreCase);

    // Merged search: each drive searches its own index with the
    // full limit, then hits merge, re-sort, and cap. Extension
    // filter covers the *.acd-everywhere case directly.
    public static List<Entry> Search(
        IEnumerable<SearchIndex> indexes, string query,
        string? extension, long minAllocated, SortMode sort,
        int limit)
    {
        var hits = new List<Entry>();
        foreach (SearchIndex index in indexes)
            hits.AddRange(index.Search(query, extension,
                minAllocated, null, sort, limit));
        SearchIndex.SortEntries(hits, sort);
        if (hits.Count > limit)
            hits.RemoveRange(limit, hits.Count - limit);
        return hits;
    }

    public static List<Entry> TopFiles(
        IEnumerable<SearchIndex> indexes, int limit)
    {
        var rows = new List<Entry>();
        foreach (SearchIndex index in indexes)
            rows.AddRange(index.TopFiles(limit));
        SearchIndex.SortEntries(rows, SortMode.SizeDesc);
        if (rows.Count > limit)
            rows.RemoveRange(limit, rows.Count - limit);
        return rows;
    }

    public static List<Entry> TopFolders(
        IEnumerable<SearchIndex> indexes, int limit)
    {
        var rows = new List<Entry>();
        foreach (SearchIndex index in indexes)
            rows.AddRange(index.TopFolders(limit));
        SearchIndex.SortEntries(rows, SortMode.SizeDesc);
        if (rows.Count > limit)
            rows.RemoveRange(limit, rows.Count - limit);
        return rows;
    }

    public static List<FileTypeStat> FileTypes(
        IEnumerable<SearchIndex> indexes, int limit = 200)
    {
        var byExt = new Dictionary<string, FileTypeStat>(
            StringComparer.OrdinalIgnoreCase);
        foreach (SearchIndex index in indexes)
            foreach (FileTypeStat stat in
                     IndexAnalytics.FileTypes(index, int.MaxValue))
            {
                if (!byExt.TryGetValue(stat.Extension,
                        out FileTypeStat? merged))
                {
                    merged = new FileTypeStat
                    {
                        Extension = stat.Extension,
                    };
                    byExt[stat.Extension] = merged;
                }
                merged.Count += stat.Count;
                merged.Allocated += stat.Allocated;
                merged.Logical += stat.Logical;
            }
        var list = new List<FileTypeStat>(byExt.Values);
        list.Sort((a, b) => b.Allocated.CompareTo(a.Allocated));
        if (list.Count > limit)
            list.RemoveRange(limit, list.Count - limit);
        return list;
    }

    // Synthetic root whose children are the drive roots, so the
    // treemap and folder list show the whole computer at once.
    public static Entry SyntheticRoot(
        IEnumerable<SearchIndex> indexes)
    {
        var root = new Entry
        {
            Id = -1,
            Name = "ALL DRIVES",
            Path = "ALL",
            ParentId = -1,
            IsDirectory = true,
        };
        foreach (SearchIndex index in indexes)
        {
            if (index.Root == null) continue;
            root.Children.Add(index.Root);
            root.TotalAllocated += index.Root.TotalAllocated;
            root.TotalLogical += index.Root.TotalLogical;
        }
        root.Children.Sort((a, b) =>
            b.TotalAllocated.CompareTo(a.TotalAllocated));
        return root;
    }

    // "C: 1,234 files | D: 567 files" counts-per-drive line.
    public static string CountsLine(
        IEnumerable<(string Drive, SearchIndex Index)> ready,
        Func<long, string> formatCount)
    {
        var parts = new List<string>();
        foreach (var (drive, index) in ready)
            parts.Add(drive + ": " + formatCount(index.FileCount) +
                      " files, " + formatCount(index.FolderCount) +
                      " folders");
        return string.Join("  |  ", parts);
    }
}
