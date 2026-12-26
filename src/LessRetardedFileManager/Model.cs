using System;
using System.Collections.Generic;
using System.Linq;

namespace LessRetardedFileManager;

// One $FILE_NAME attribute occurrence. A record with several of these
// is a hard-linked file (or a Win32 name plus its DOS 8.3 alias).
public sealed class RawName
{
    public long ParentId;
    public string Name = "";
    public int Namespace; // 0 POSIX, 1 Win32, 2 DOS, 3 Win32+DOS
}

// One $DATA attribute occurrence. Extents of the same stream can live
// in extension records; IndexBuilder takes the max sizes per stream
// name so extents never double-count.
public sealed class RawData
{
    public string StreamName = ""; // "" = unnamed main stream
    public long Allocated;         // bytes of clusters actually allocated
    public long Logical;           // bytes of file content
    public bool Resident;
    public bool Sparse;
    public bool Compressed;
    public bool Encrypted;
}

// One parsed MFT FILE record, before tree building.
public sealed class RawRecord
{
    public long Id;
    public long BaseId; // nonzero = extension record of BaseId
    public bool InUse;
    public bool IsDirectory;
    public int LinkCount;
    public DateTime ModifiedUtc;
    public List<RawName> Names = new List<RawName>();
    public List<RawData> Data = new List<RawData>();
}

// One indexed file or folder, path resolved, sizes rolled up.
public sealed class Entry
{
    public long Id;
    public string Name = "";
    public string Path = "";
    public long ParentId = -1;
    public bool IsDirectory;
    public long Allocated;      // own allocated bytes (files); 0 for folders
    public long Logical;        // own logical bytes (files)
    public long TotalAllocated; // folder rollup incl. descendants; = Allocated for files
    public long TotalLogical;
    public int LinkCount;
    public int NameCount;       // hard-link names seen (Win32 namespaces)
    public DateTime ModifiedUtc;
    public string Streams = ""; // named ADS summary, "" when none
    public bool Sparse;
    public bool Compressed;
    public List<Entry> Children = new List<Entry>();

    public string Extension
    {
        get
        {
            if (IsDirectory) return "";
            int dot = Name.LastIndexOf('.');
            return dot > 0 ? Name.Substring(dot + 1).ToLowerInvariant() : "";
        }
    }
}

public sealed class SearchIndex
{
    public string Drive = "";
    public List<Entry> Entries = new List<Entry>();
    public Dictionary<long, Entry> ById = new Dictionary<long, Entry>();
    public Entry? Root;
    public long FileCount;
    public long FolderCount;
    public long TotalAllocated;
    public long TotalLogical;

    // Instant in-RAM search. Tokens are ANDed substrings, case-insensitive.
    public List<Entry> Search(string query, string? extension, long minAllocated,
        DateTime? modifiedAfter, SortMode sort, int limit)
    {
        string[] tokens = (query ?? "")
            .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.ToLowerInvariant()).ToArray();
        string? ext = string.IsNullOrWhiteSpace(extension)
            ? null : extension.Trim().TrimStart('.').ToLowerInvariant();

        var hits = new List<Entry>();
        foreach (Entry e in Entries)
        {
            if (e.TotalAllocated < minAllocated && e.Allocated < minAllocated) continue;
            if (ext != null && e.Extension != ext) continue;
            if (modifiedAfter.HasValue && e.ModifiedUtc < modifiedAfter.Value) continue;
            if (tokens.Length > 0)
            {
                string hay = e.Name.ToLowerInvariant();
                bool ok = true;
                foreach (string t in tokens)
                    if (!hay.Contains(t)) { ok = false; break; }
                if (!ok) continue;
            }
            hits.Add(e);
        }
        SortEntries(hits, sort);
        if (hits.Count > limit) hits.RemoveRange(limit, hits.Count - limit);
        return hits;
    }

    public List<Entry> TopFiles(int limit)
    {
        var files = Entries.Where(e => !e.IsDirectory).ToList();
        SortEntries(files, SortMode.SizeDesc);
        if (files.Count > limit) files.RemoveRange(limit, files.Count - limit);
        return files;
    }

    public List<Entry> TopFolders(int limit)
    {
        var folders = Entries.Where(e => e.IsDirectory).ToList();
        SortEntries(folders, SortMode.SizeDesc);
        if (folders.Count > limit) folders.RemoveRange(limit, folders.Count - limit);
        return folders;
    }

    public static void SortEntries(List<Entry> list, SortMode sort)
    {
        switch (sort)
        {
            case SortMode.SizeDesc:
                list.Sort((a, b) => b.TotalAllocated.CompareTo(a.TotalAllocated));
                break;
            case SortMode.NameAsc:
                list.Sort((a, b) => string.Compare(a.Name, b.Name,
                    StringComparison.OrdinalIgnoreCase));
                break;
            case SortMode.DateDesc:
                list.Sort((a, b) => b.ModifiedUtc.CompareTo(a.ModifiedUtc));
                break;
        }
    }
}

public enum SortMode { SizeDesc, NameAsc, DateDesc }

public static class IndexBuilder
{
    // Namespace preference: Win32 first, then Win32+DOS, POSIX, DOS last.
    private static int NamespaceRank(int ns)
    {
        switch (ns)
        {
            case 1: return 0;
            case 3: return 1;
            case 0: return 2;
            default: return 3;
        }
    }

    public static SearchIndex Build(List<RawRecord> records, string drive)
    {
        var index = new SearchIndex { Drive = drive };

        // Merge extension records into their base record.
        var merged = new Dictionary<long, RawRecord>();
        foreach (RawRecord r in records)
        {
            if (!r.InUse) continue;
            long key = r.BaseId != 0 ? r.BaseId : r.Id;
            if (!merged.TryGetValue(key, out RawRecord? m))
            {
                m = new RawRecord { Id = key };
                merged[key] = m;
            }
            if (r.BaseId == 0)
            {
                m.InUse = true;
                m.IsDirectory = r.IsDirectory;
                m.LinkCount = r.LinkCount;
                m.ModifiedUtc = r.ModifiedUtc;
            }
            m.Names.AddRange(r.Names);
            m.Data.AddRange(r.Data);
            if (m.ModifiedUtc == default) m.ModifiedUtc = r.ModifiedUtc;
        }

        foreach (RawRecord r in merged.Values)
        {
            // Pick primary name: best namespace, then longest.
            if (r.Names.Count == 0) continue; // no name: metadata, skip
            RawName? primary = null;
            int winNameCount = 0;
            foreach (RawName n in r.Names)
            {
                if (n.Namespace == 2) continue;
                winNameCount++;
                if (primary == null ||
                    NamespaceRank(n.Namespace) < NamespaceRank(primary.Namespace) ||
                    (NamespaceRank(n.Namespace) == NamespaceRank(primary.Namespace) &&
                     n.Name.Length > primary.Name.Length))
                    primary = n;
            }
            primary ??= r.Names[0];

            var e = new Entry
            {
                Id = r.Id,
                Name = primary.Name,
                ParentId = primary.ParentId,
                IsDirectory = r.IsDirectory,
                LinkCount = r.LinkCount,
                NameCount = Math.Max(1, winNameCount),
                ModifiedUtc = r.ModifiedUtc,
            };

            // Sizes: allocated sums across extents of a stream (each
            // extent owns distinct clusters); logical is max per stream
            // (header repeats total). Hard links exist once: counted once.
            var streamLogical = new Dictionary<string, long>();
            foreach (RawData d in r.Data)
            {
                e.Allocated += d.Allocated;
                if (!streamLogical.TryGetValue(d.StreamName, out long cur) ||
                    d.Logical > cur)
                    streamLogical[d.StreamName] = d.Logical;
                e.Sparse |= d.Sparse;
                e.Compressed |= d.Compressed;
            }
            var ads = new List<string>();
            foreach (var kv in streamLogical)
            {
                e.Logical += kv.Value;
                if (kv.Key.Length > 0)
                    ads.Add(kv.Key + " (" + Format.Bytes(kv.Value) + ")");
            }
            e.Streams = string.Join(", ", ads);
            if (e.IsDirectory) { e.Allocated = 0; e.Logical = 0; }
            e.TotalAllocated = e.Allocated;
            e.TotalLogical = e.Logical;

            index.ById[e.Id] = e;
            index.Entries.Add(e);
        }

        RebuildTree(index);
        return index;
    }

    // (Re)link children, resolve paths, roll up totals, recount.
    // Used after build, after loading a persisted index, and
    // after applying USN deltas. Resets Path/Children/Totals so
    // renames and moves resolve fresh.
    public static void RebuildTree(SearchIndex index)
    {
        string drive = index.Drive;
        index.ById.Clear();
        foreach (Entry e in index.Entries)
        {
            e.Children.Clear();
            e.Path = "";
            e.TotalAllocated = e.IsDirectory ? 0 : e.Allocated;
            e.TotalLogical = e.IsDirectory ? 0 : e.Logical;
            index.ById[e.Id] = e;
        }
        index.Root = null;

        // Root of an NTFS volume is record 5, name ".".
        if (index.ById.TryGetValue(5, out Entry? root))
        {
            index.Root = root;
            root.Name = drive + ":\\";
            root.Path = drive + ":\\";
            root.ParentId = -1;
        }

        // Link children to primary parents only: hard links roll up once.
        foreach (Entry e in index.Entries)
        {
            if (e == index.Root) continue;
            if (index.ById.TryGetValue(e.ParentId, out Entry? parent) && parent != e)
                parent.Children.Add(e);
        }

        // Resolve paths and depths memoized: each entry walks up only
        // until it hits an already-resolved ancestor. Cycle/orphan safe.
        var depthOf = new Dictionary<long, int>(index.Entries.Count);
        if (index.Root != null) depthOf[index.Root.Id] = 0;
        int maxDepth = 0;
        foreach (Entry e in index.Entries)
        {
            if (e.Path.Length > 0 && depthOf.ContainsKey(e.Id)) continue;
            var chain = new List<Entry>();
            var seen = new HashSet<long>();
            Entry cur = e;
            string basePath;
            int baseDepth;
            while (true)
            {
                if (cur == index.Root)
                {
                    basePath = drive + ":\\";
                    baseDepth = 0;
                    depthOf[cur.Id] = 0;
                    break;
                }
                if (cur.Path.Length > 0 && depthOf.TryGetValue(cur.Id, out baseDepth))
                {
                    basePath = cur.Path;
                    break;
                }
                if (!seen.Add(cur.Id))
                {
                    basePath = drive + ":\\[cycle]";
                    baseDepth = 0;
                    break;
                }
                chain.Add(cur);
                if (cur.ParentId < 0 ||
                    !index.ById.TryGetValue(cur.ParentId, out Entry? parent))
                {
                    basePath = drive + ":\\[orphan]";
                    baseDepth = 0;
                    break;
                }
                cur = parent;
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                Entry node = chain[i];
                baseDepth++;
                basePath = basePath.EndsWith("\\")
                    ? basePath + node.Name
                    : basePath + "\\" + node.Name;
                node.Path = basePath;
                depthOf[node.Id] = baseDepth;
                if (baseDepth > maxDepth) maxDepth = baseDepth;
            }
        }

        // Roll up folder totals deepest first via depth buckets.
        var buckets = new List<Entry>[maxDepth + 1];
        foreach (Entry e in index.Entries)
        {
            if (!e.IsDirectory) continue;
            int d = depthOf.TryGetValue(e.Id, out int dd) ? dd : 0;
            (buckets[d] ??= new List<Entry>()).Add(e);
        }
        for (int d = maxDepth; d >= 0; d--)
        {
            if (buckets[d] == null) continue;
            foreach (Entry e in buckets[d])
            {
                long alloc = 0, logical = 0;
                foreach (Entry c in e.Children)
                {
                    alloc += c.TotalAllocated;
                    logical += c.TotalLogical;
                }
                e.TotalAllocated = alloc;
                e.TotalLogical = logical;
            }
        }

        index.FileCount = index.Entries.Count(e => !e.IsDirectory);
        index.FolderCount = index.Entries.Count(e => e.IsDirectory);
        if (index.Root != null)
        {
            index.TotalAllocated = index.Root.TotalAllocated;
            index.TotalLogical = index.Root.TotalLogical;
        }
        else
        {
            index.TotalAllocated = index.Entries.Sum(e => e.Allocated);
            index.TotalLogical = index.Entries.Sum(e => e.Logical);
        }
    }

}

public static class Format
{
    public static string Bytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return u == 0
            ? bytes + " B"
            : v.ToString("0.00") + " " + units[u];
    }

    public static string Count(long n) => n.ToString("N0");
}
