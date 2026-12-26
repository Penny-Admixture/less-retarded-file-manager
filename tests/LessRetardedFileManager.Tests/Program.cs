using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using LessRetardedFileManager;

// Synthetic NTFS tests: build FILE records byte by byte, parse them
// back, and assert tree/search behavior. No live volume needed.
internal static class Program
{
    private static int _failures;

    private static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
        if (!condition) _failures++;
    }

    private static int Main()
    {
        TestDataRuns();
        TestRecordParse();
        TestFixupRejectsCorruption();
        TestHardLinkRollup();
        TestSearchFilterSort();
        TestOrphanAndCycle();
        TestAdsAndSparse();
        TestDefaultSession();
        TestMultipleQuadsRestore();
        TestLegacyStateMigration();
        TestSharedIndexScanOnce();
        TestFileTypeBreakdown();
        TestThemePersistence();
        TestIndexPersistenceRoundtrip();
        TestUsnDeltaApply();
        TestUsnRecordParse();
        TestJournalWrapValidation();
        TestIndexAgeDisplay();
        TestCacheLoadDifferential();
        TestCacheWrapFallbackRescan();
        TestShellLayoutBuild7();
        TestJumpTargets();
        TestGooseThemes();
        TestAllDrives();
        Console.WriteLine(_failures == 0 ? "ALL PASS" : _failures + " FAILURES");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestDataRuns()
    {
        // run1: len 0x10 clusters at LCN 0x100; run2: len 8, delta -0x40;
        // run3: sparse len 4; terminator.
        byte[] buf = { 0x21, 0x10, 0x00, 0x01, 0x21, 0x08, 0xC0, 0xFF,
                       0x01, 0x04, 0x00 };
        var runs = MftRecordParser.DecodeDataRuns(buf, 0, buf.Length);
        Check(runs.Count == 3, "dataruns count");
        Check(runs[0].Lcn == 0x100 && runs[0].LengthClusters == 0x10,
            "dataruns first");
        Check(runs[1].Lcn == 0x100 - 0x40 && runs[1].LengthClusters == 8,
            "dataruns negative delta");
        Check(runs[2].Lcn == -1 && runs[2].LengthClusters == 4,
            "dataruns sparse hole");
    }

    // Build a 1024-byte FILE record, 512-byte sectors, fixup applied.
    private static byte[] BuildRecord(long id, bool isDir, long parentId,
        string name, int ns, long allocated, long logical,
        string? adsName = null, long adsLogical = 0, ushort dataFlags = 0)
    {
        var rec = new byte[1024];
        void U16(int off, int v) =>
            BitConverter.GetBytes((ushort)v).CopyTo(rec, off);
        void U32(int off, uint v) =>
            BitConverter.GetBytes(v).CopyTo(rec, off);
        void U64(int off, long v) =>
            BitConverter.GetBytes(v).CopyTo(rec, off);

        Encoding.ASCII.GetBytes("FILE").CopyTo(rec, 0);
        int usaOff = 48;
        U16(4, usaOff);
        U16(6, 3); // 2 sectors + sequence
        U16(16, 1); // sequence
        U16(18, 1); // link count
        int attrOff = 56;
        U16(20, attrOff);
        U16(22, 0x0001 | (isDir ? 0x0002 : 0));
        U32(44, (uint)id);

        int pos = attrOff;
        // $FILE_NAME resident
        int nameBytes = name.Length * 2;
        int valueLen = 66 + nameBytes;
        int attrLen = 24 + ((valueLen + 7) & ~7);
        U32(pos, 0x30);
        U32(pos + 4, (uint)attrLen);
        rec[pos + 8] = 0;
        U16(pos + 16, valueLen);
        U16(pos + 20, 24);
        int v = pos + 24;
        U64(v, parentId);
        U64(v + 16, DateTime.UtcNow.ToFileTimeUtc());
        rec[v + 64] = (byte)name.Length;
        rec[v + 65] = (byte)ns;
        Encoding.Unicode.GetBytes(name).CopyTo(rec, v + 66);
        pos += attrLen;

        // $DATA non-resident unnamed
        attrLen = 64;
        U32(pos, 0x80);
        U32(pos + 4, (uint)attrLen);
        rec[pos + 8] = 1;
        U16(pos + 12, dataFlags);
        U16(pos + 32, 64); // runlist offset
        U64(pos + 40, allocated);
        U64(pos + 48, logical);
        pos += attrLen;

        if (adsName != null)
        {
            int adsNameBytes = adsName.Length * 2;
            attrLen = 64 + ((adsNameBytes + 7) & ~7);
            U32(pos, 0x80);
            U32(pos + 4, (uint)attrLen);
            rec[pos + 8] = 1;
            rec[pos + 9] = (byte)adsName.Length;
            U16(pos + 10, 64);
            U16(pos + 32, 64 + adsNameBytes);
            U64(pos + 40, 4096);
            U64(pos + 48, adsLogical);
            Encoding.Unicode.GetBytes(adsName).CopyTo(rec, pos + 64);
            pos += attrLen;
        }

        U32(pos, 0xFFFFFFFF);
        U16(24, pos + 8); // used size

        // Fixup: sequence 0xBEEF, save sector tails into USA.
        U16(usaOff, 0xBEEF);
        for (int i = 0; i < 2; i++)
        {
            int tail = (i + 1) * 512 - 2;
            U16(usaOff + 2 + i * 2, BitConverter.ToUInt16(rec, tail));
            U16(tail, 0xBEEF);
        }
        return rec;
    }

    private static void TestRecordParse()
    {
        byte[] raw = BuildRecord(42, false, 5, "kerbal-save.sfs", 1,
            8192, 7000);
        RawRecord? rec = MftRecordParser.Parse(raw, 512, 42);
        Check(rec != null && rec.InUse && !rec.IsDirectory, "parse in-use file");
        Check(rec!.Id == 42, "parse id");
        Check(rec.Names.Count == 1 && rec.Names[0].Name == "kerbal-save.sfs" &&
              rec.Names[0].ParentId == 5 && rec.Names[0].Namespace == 1,
            "parse file name");
        Check(rec.Data.Count == 1 && rec.Data[0].Allocated == 8192 &&
              rec.Data[0].Logical == 7000 && !rec.Data[0].Resident,
            "parse data sizes");
    }

    private static void TestFixupRejectsCorruption()
    {
        byte[] raw = BuildRecord(43, false, 5, "x.bin", 1, 4096, 1);
        raw[510] = 0x00; // break sector tail sequence
        raw[511] = 0x00;
        RawRecord? rec = MftRecordParser.Parse(raw, 512, 43);
        Check(rec == null, "fixup corruption rejected");
    }

    private static RawRecord Raw(long id, bool dir, long parent, string name,
        long allocated, long logical, int ns = 1)
    {
        var r = new RawRecord
        {
            Id = id, InUse = true, IsDirectory = dir, LinkCount = 1,
            ModifiedUtc = DateTime.UtcNow,
        };
        r.Names.Add(new RawName { ParentId = parent, Name = name, Namespace = ns });
        if (!dir)
            r.Data.Add(new RawData
            {
                StreamName = "", Allocated = allocated, Logical = logical,
            });
        return r;
    }

    private static void TestHardLinkRollup()
    {
        var records = new List<RawRecord>
        {
            Raw(5, true, 5, ".", 0, 0),
            Raw(10, true, 5, "Games", 0, 0),
            Raw(11, true, 5, "Backup", 0, 0),
        };
        // One record, two Win32 names in two folders: hard link.
        var linked = Raw(20, false, 10, "big.iso", 1_000_000, 999_999);
        linked.Names.Add(new RawName
            { ParentId = 11, Name = "big-copy.iso", Namespace = 1 });
        linked.LinkCount = 2;
        records.Add(linked);
        records.Add(Raw(21, false, 11, "small.txt", 4096, 10));

        SearchIndex index = IndexBuilder.Build(records, "C");
        Check(index.Root!.TotalAllocated == 1_000_000 + 4096,
            "hard link space counted once");
        Entry games = index.ById[10];
        Entry backup = index.ById[11];
        Check(games.TotalAllocated + backup.TotalAllocated ==
              index.Root.TotalAllocated,
            "folder rollups sum to root");
        Check(index.ById[20].NameCount == 2, "hard link names recorded");
        Check(index.ById[20].Path.StartsWith("C:\\"),
            "path reconstruction rooted");
    }

    private static void TestSearchFilterSort()
    {
        var records = new List<RawRecord>
        {
            Raw(5, true, 5, ".", 0, 0),
            Raw(30, false, 5, "Kerbal Space Program.exe", 5000, 5000),
            Raw(31, false, 5, "kerbal-save.sfs", 9000, 9000),
            Raw(32, false, 5, "other.exe", 7000, 7000),
        };
        SearchIndex index = IndexBuilder.Build(records, "C");
        var hits = index.Search("kerbal", null, 0, null, SortMode.SizeDesc, 10);
        Check(hits.Count == 2 && hits[0].Name == "kerbal-save.sfs",
            "search substring + size sort");
        hits = index.Search("", "exe", 6000, null, SortMode.NameAsc, 10);
        Check(hits.Count == 1 && hits[0].Name == "other.exe",
            "search extension + min size filter");
        hits = index.Search("kerbal space", null, 0, null, SortMode.NameAsc, 10);
        Check(hits.Count == 1, "search tokens ANDed");
    }

    private static void TestOrphanAndCycle()
    {
        var records = new List<RawRecord>
        {
            Raw(5, true, 5, ".", 0, 0),
            Raw(40, false, 9999, "orphan.txt", 4096, 1),
            Raw(41, true, 42, "loopA", 0, 0),
            Raw(42, true, 41, "loopB", 0, 0),
        };
        SearchIndex index = IndexBuilder.Build(records, "C");
        Check(index.ById[40].Path.Contains("[orphan]"), "orphan path labelled");
        Check(index.ById[41].Path.Contains("[cycle]"), "cycle path labelled");
    }

    private static void TestAdsAndSparse()
    {
        byte[] raw = BuildRecord(50, false, 5, "movie.mkv", 1,
            1_000_000, 5_000_000, adsName: "Zone.Identifier",
            adsLogical: 26, dataFlags: 0x8000);
        RawRecord? rec = MftRecordParser.Parse(raw, 512, 50);
        Check(rec != null && rec.Data.Count == 2, "ads stream parsed");
        Check(rec!.Data[0].Sparse, "sparse flag parsed");
        Check(rec.Data[1].StreamName == "Zone.Identifier" &&
              rec.Data[1].Logical == 26, "ads name and size");

        var records = new List<RawRecord>
        {
            Raw(5, true, 5, ".", 0, 0),
            rec,
        };
        SearchIndex index = IndexBuilder.Build(records, "C");
        Entry e = index.ById[50];
        Check(e.Allocated == 1_000_000 + 4096, "ads allocated summed");
        Check(e.Streams.Contains("Zone.Identifier"), "ads listed on entry");
        Check(e.Sparse, "sparse carried to entry");
    }

    private static void TestDefaultSession()
    {
        SessionState d = SessionState.Default("C");
        Check(d.Tabs.Count == 3, "default session three tabs");
        Check(d.Tabs[0].Kind == TabKind.Quad, "default first quad");
        Check(d.Tabs[1].Kind == TabKind.Search, "default second search");
        Check(d.Tabs[2].Kind == TabKind.TreeSize, "default third treesize");
        Check(d.Tabs[0].Paths.Count == 4, "default quad four panes");
        Check(d.SelectedIndex == 0, "default quad selected");
    }

    private static void TestMultipleQuadsRestore()
    {
        var session = new SessionState { SelectedIndex = 3 };
        session.Tabs.Add(TabSessionState.Quad("C",
            new[] { "C:\\Users", "D:\\music", "C:\\", "F:\\caches" }));
        session.Tabs[0].Title = "WORK QUAD";
        session.Tabs.Add(TabSessionState.Search("C", "C:\\Users", "mp4"));
        session.Tabs.Add(TabSessionState.TreeSize("C"));
        session.Tabs.Add(TabSessionState.Quad("D",
            new[] { "D:\\a", "D:\\b" }));
        session.Tabs[3].Title = "SECOND QUAD";
        string json = session.Serialize();
        SessionState? back = SessionState.Deserialize(json);
        Check(back != null, "session roundtrip parses");
        Check(back!.Tabs.Count == 4, "session roundtrip four tabs");
        Check(back.Tabs.Count(t => t.Kind == TabKind.Quad) == 2,
            "multiple quad tabs survive");
        Check(back.Tabs[0].Title == "WORK QUAD", "renamed quad title");
        Check(back.Tabs[0].Paths[1] == "D:\\music", "quad pane path kept");
        Check(back.Tabs[3].Paths.Count == 4, "short quad padded to four");
        Check(back.Tabs[1].Query == "mp4", "search query kept");
        Check(back.SelectedIndex == 3, "selected tab kept");
        Check(SessionState.Deserialize("not json") == null,
            "garbage state rejected");
        Check(SessionState.Deserialize("") == null, "empty state rejected");
    }

    private static void TestLegacyStateMigration()
    {
        string legacy = "[{\"Drive\":\"C\",\"Path\":\"C:\\\\Users\"," +
            "\"ColorHex\":\"#6D4C9F\"}]";
        SessionState? back = SessionState.Deserialize(legacy);
        Check(back != null && back.Tabs.Count == 3,
            "legacy state becomes trio");
        Check(back!.Tabs[0].Kind == TabKind.Quad, "legacy quad prepended");
        Check(back.Tabs[1].Kind == TabKind.Search, "legacy tab is search");
        Check(back.Tabs[1].Paths[0] == "C:\\Users", "legacy path kept");
        Check(back.Tabs[2].Kind == TabKind.TreeSize,
            "legacy treesize appended");
    }

    private static void TestSharedIndexScanOnce()
    {
        IndexStore.ClearForTests();
        int scans = 0;
        IndexStore.ScannerOverride = (drive, progress) =>
        {
            scans++;
            var index = new SearchIndex { Drive = drive };
            return (index, new ScanStats { Drive = drive });
        };
        var first = IndexStore.ScanAsync("C").GetAwaiter().GetResult();
        var second = IndexStore.ScanAsync("c").GetAwaiter().GetResult();
        var third = IndexStore.ScanAsync("C:\\").GetAwaiter().GetResult();
        Check(scans == 1, "shared index scans once per drive");
        Check(object.ReferenceEquals(first.Index, second.Index) &&
              object.ReferenceEquals(first.Index, third.Index),
            "every tab gets same index instance");
        Check(IndexStore.TryGet("C", out SearchIndex? got, out _) &&
              object.ReferenceEquals(got, first.Index),
            "index store tryget shared");
        IndexStore.ClearForTests();
    }

    private static void TestFileTypeBreakdown()
    {
        var index = new SearchIndex { Drive = "C" };
        index.Entries.Add(new Entry { Name = "a.mp4", Allocated = 300, Logical = 300 });
        index.Entries.Add(new Entry { Name = "b.mp4", Allocated = 200, Logical = 200 });
        index.Entries.Add(new Entry { Name = "c.wav", Allocated = 100, Logical = 100 });
        index.Entries.Add(new Entry { Name = "folder", IsDirectory = true, Allocated = 999 });
        var types = IndexAnalytics.FileTypes(index);
        Check(types.Count == 2, "file types grouped");
        Check(types[0].Extension == "mp4" && types[0].Count == 2 &&
              types[0].Allocated == 500, "file types biggest first");
    }

    private static void TestThemePersistence()
    {
        ThemeSettings plum = ThemeSettings.HousePlum();
        Check(plum.Opacity == 0.88, "theme plum opacity default");
        Check(plum.ContrastWarning() == null, "theme plum contrast ok");
        var custom = new ThemeSettings
        {
            Opacity = 0.70,
            ForegroundHex = "#ffffff",
            BackgroundHex = "101010",
            PanelHex = "#202020",
            AccentHex = "#A58FD0",
            TextPicturePath = "C:\\pics\\trippy.png",
            BackgroundPicturePath = "C:\\pics\\bg.jpg",
            BackgroundFit = PictureFit.Tile,
        };
        ThemeSettings? back = ThemeSettings.Deserialize(custom.Serialize());
        Check(back != null && back.Opacity == 0.70, "theme opacity kept");
        Check(back!.ForegroundHex == "#FFFFFF", "theme hex normalized");
        Check(back.BackgroundHex == "#101010", "theme bg hex repaired");
        Check(back.TextPicturePath.EndsWith("trippy.png"),
            "theme text picture kept");
        Check(back.BackgroundPicturePath.EndsWith("bg.jpg"),
            "theme bg picture kept");
        Check(back.BackgroundFit == PictureFit.Tile, "theme fit kept");
        var wild = new ThemeSettings { Opacity = 5.0, ForegroundHex = "junk" };
        wild.Normalize();
        Check(wild.Opacity == 1.0, "theme opacity clamped");
        Check(wild.ForegroundHex == "#E8DFF2", "theme bad hex falls back");
        var low = new ThemeSettings
        {
            ForegroundHex = "#3A0A2A",
            BackgroundHex = "#050505",
        };
        Check(low.ContrastWarning() != null,
            "theme deep purple on black warns");
        Check(ThemeSettings.ContrastRatio("#FFFFFF", "#000000") > 20,
            "theme contrast ratio sane");
        Check(ThemeSettings.Deserialize("nope") == null,
            "theme garbage rejected");
    }
    private static void TestGooseThemes()
    {
        Check(GooseThemes.Gallery.Length == 75,
            "goose gallery 75 themes");
        Check(GooseThemes.Gallery.Select(t => t.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() == 75,
            "goose theme names unique");
        Check(GooseThemes.Gallery.Select(t => t.Family)
                .Distinct().Count() == 10,
            "goose theme families 10");
        // Exact source spot checks (goose tab_colors.py).
        GooseTheme? outrun = GooseThemes.ByName("Outrun");
        Check(outrun != null && outrun.BackgroundHex == "#0D0221" &&
              outrun.TextHex == "#FF6AD5" &&
              outrun.AccentHex == "#FFFB96" &&
              outrun.Family == "neon", "goose Outrun exact");
        foreach (string name in new[]
        {
            "Acid", "Tron", "Cyber Lime on Violet", "Desert Noon",
            "Olive Grove", "Rust & Denim", "Mushroom",
        })
            Check(GooseThemes.ByName(name) != null,
                "goose theme present " + name);
        Check(GooseThemes.ByName("nope") == null,
            "goose unknown theme null");
        Check(GooseThemes.Gallery.All(t =>
                t.Contrast > 2.5 && t.PanelHex.Length == 7 &&
                t.SelectedHex.Length == 7),
            "goose contrast and derived slots sane");
        GooseTheme acid = GooseThemes.ByName("Acid")!;
        Check(Math.Abs(acid.Contrast - 16.21) < 0.05,
            "goose Acid contrast matches gallery 16.21");
        var settings = new ThemeSettings
        {
            Opacity = 0.70,
            TextPicturePath = "C:\\pics\\trippy.png",
            BackgroundPicturePath = "C:\\pics\\bg.jpg",
        };
        acid.ApplyTo(settings);
        Check(settings.ThemeName == "Acid" &&
              settings.BackgroundHex == "#0B0B0B" &&
              settings.ForegroundHex == "#B6FF00" &&
              settings.PanelHex == acid.PanelHex,
            "goose apply sets colors and name");
        Check(settings.Opacity == 0.70 &&
              settings.TextPicturePath.EndsWith("trippy.png") &&
              settings.BackgroundPicturePath.EndsWith("bg.jpg"),
            "goose apply keeps transparency and pictures");
        ThemeSettings? back =
            ThemeSettings.Deserialize(settings.Serialize());
        Check(back != null && back.ThemeName == "Acid",
            "goose theme name persists theme.json");
        Check(ThemeSettings.HousePlum().ThemeName == "",
            "house plum remains default unnamed");
    }

    private static SearchIndex DriveIndex(string drive,
        params (string Name, long Size)[] files)
    {
        var index = new SearchIndex { Drive = drive };
        var root = new Entry
        {
            Id = 5, Name = ".", Path = drive + ":\\",
            IsDirectory = true,
        };
        index.Root = root;
        index.Entries.Add(root);
        long id = 10;
        foreach (var (name, size) in files)
        {
            var e = new Entry
            {
                Id = id++, Name = name, ParentId = 5,
                Path = drive + ":\\" + name,
                Allocated = size, Logical = size,
                TotalAllocated = size, TotalLogical = size,
            };
            root.Children.Add(e);
            root.TotalAllocated += size;
            index.Entries.Add(e);
            index.FileCount++;
        }
        index.FolderCount = 1;
        index.TotalAllocated = root.TotalAllocated;
        return index;
    }

    private static void TestAllDrives()
    {
        Check(AllDrives.IsAll("ALL") && AllDrives.IsAll("all:") &&
              !AllDrives.IsAll("C"), "all-drives key recognized");
        SearchIndex c = DriveIndex("C",
            ("song.acd", 300), ("notes.txt", 100));
        SearchIndex d = DriveIndex("D",
            ("backup.acd", 900), ("movie.mp4", 5000));
        var indexes = new List<SearchIndex> { c, d };
        List<Entry> acd = AllDrives.Search(indexes, "",
            "acd", 0, SortMode.SizeDesc, 100);
        Check(acd.Count == 2 && acd[0].Path == "D:\\backup.acd" &&
              acd[1].Path == "C:\\song.acd",
            "all search *.acd everywhere, drive in path");
        Check(AllDrives.TopFiles(indexes, 2)[0].Name == "movie.mp4",
            "all top files merged");
        List<FileTypeStat> types = AllDrives.FileTypes(indexes);
        Check(types.First(t => t.Extension == "acd").Count == 2 &&
              types.First(t => t.Extension == "acd").Allocated == 1200,
            "all file types merged");
        Entry root = AllDrives.SyntheticRoot(indexes);
        Check(root.Children.Count == 2 &&
              root.TotalAllocated == 6300 &&
              root.Children[0].Path == "D:\\",
            "all synthetic root drive children biggest first");
        string line = AllDrives.CountsLine(
            new[] { ("C", c), ("D", d) }, n => n.ToString());
        Check(line.Contains("C: 2 files") &&
              line.Contains("D: 2 files"),
            "all counts per drive line");
        var quad = TabSessionState.Quad("ALL");
        quad.Normalize();
        Check(quad.Drive == "C" && quad.Paths.All(p => p == "C:\\"),
            "all quad falls back to C panes");
        var search = TabSessionState.Search("ALL");
        search.Normalize();
        Check(search.Drive == "ALL", "all search session keeps ALL");
        var tree = TabSessionState.TreeSize("ALL");
        tree.Normalize();
        Check(tree.Drive == "ALL", "all treesize session keeps ALL");
        IndexStore.ClearForTests();
        IndexStore.DriveListOverride =
            () => new List<string> { "C", "D" };
        IndexStore.Register("C", c, new ScanStats());
        Check(!IndexStore.AllReady() &&
              IndexStore.ReadyIndexes().Count == 1,
            "all ready indexes partial");
        IndexStore.Register("D", d, new ScanStats());
        Check(IndexStore.AllReady() &&
              IndexStore.ReadyIndexes().Count == 2,
            "all ready indexes complete");
        IndexStore.ClearForTests();
    }

    private static SearchIndex SyntheticIndex()
    {
        var records = new List<RawRecord>
        {
            Raw(5, true, 5, ".", 0, 0),
            Raw(10, true, 5, "Users", 0, 0),
            Raw(11, false, 10, "song.mp4", 4096, 3000),
            Raw(12, false, 10, "notes.txt", 4096, 100),
        };
        return IndexBuilder.Build(records, "C");
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(),
            "lrfm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TestIndexPersistenceRoundtrip()
    {
        string dir = TempDir();
        SearchIndex index = SyntheticIndex();
        var stats = new ScanStats
        {
            Drive = "C", RecordsRead = 4, ScanMs = 12,
            VolumeLabel = "OS",
        };
        var meta = new IndexMeta
        {
            Drive = "C", SavedUtc = DateTime.UtcNow,
            JournalId = 777, NextUsn = 123456, Source = "scan",
        };
        IndexPersistence.Save(dir, index, stats, meta);
        PersistedIndex? back = IndexPersistence.TryLoad(dir, "C");
        Check(back != null, "persist roundtrip loads");
        Check(back!.Index.Entries.Count == 4,
            "persist entry count kept");
        Check(back.Index.ById[11].Path == "C:\\Users\\song.mp4",
            "persist path rebuilt");
        Check(back.Index.ById[11].Allocated == 4096,
            "persist size kept");
        Check(back.Index.Root != null &&
              back.Index.Root.TotalAllocated == 8192,
            "persist rollup rebuilt");
        Check(back.Meta.JournalId == 777 &&
              back.Meta.NextUsn == 123456,
            "persist journal position kept");
        Check(back.Stats.VolumeLabel == "OS",
            "persist stats kept");
        Check(IndexPersistence.TryLoad(dir, "D") == null,
            "persist wrong drive rejected");
        // Corrupt one payload byte: checksum must reject.
        string path = IndexPersistence.FilePath(dir, "C");
        byte[] bytes = File.ReadAllBytes(path);
        bytes[40] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Check(IndexPersistence.TryLoad(dir, "C") == null,
            "persist checksum rejects corruption");
        Directory.Delete(dir, true);
    }

    private static void TestUsnDeltaApply()
    {
        SearchIndex index = SyntheticIndex();
        var records = new List<UsnRecord>
        {
            // create new file under Users
            new UsnRecord { Id = 20, ParentId = 10,
                Name = "new.mkv", Reason = UsnReason.FileCreate },
            // rename notes.txt -> renamed.txt, moved to root
            new UsnRecord { Id = 12, ParentId = 10,
                Name = "notes.txt",
                Reason = UsnReason.RenameOldName },
            new UsnRecord { Id = 12, ParentId = 5,
                Name = "renamed.txt",
                Reason = UsnReason.RenameNewName },
            // resize song.mp4
            new UsnRecord { Id = 11, ParentId = 10,
                Name = "song.mp4",
                Reason = UsnReason.DataExtend | UsnReason.Close },
            // delete a folder subtree (create then delete dir)
            new UsnRecord { Id = 30, ParentId = 5, Name = "gone",
                Reason = UsnReason.FileCreate,
                FileAttributes = 0x10 },
            new UsnRecord { Id = 31, ParentId = 30,
                Name = "child.bin", Reason = UsnReason.FileCreate },
        };
        UsnJournal.ApplyDelta(index, records,
            e => (8192L, 7000L, DateTime.UtcNow));
        Check(index.ById.ContainsKey(20) &&
              index.ById[20].Path == "C:\\Users\\new.mkv",
            "usn create applied");
        Check(index.ById[12].Path == "C:\\renamed.txt",
            "usn rename+move applied");
        Check(index.ById[11].Allocated == 8192,
            "usn resize probed");
        var deletes = new List<UsnRecord>
        {
            new UsnRecord { Id = 30, ParentId = 5, Name = "gone",
                Reason = UsnReason.FileDelete,
                FileAttributes = 0x10 },
        };
        UsnDeltaResult result =
            UsnJournal.ApplyDelta(index, deletes, e => null);
        Check(!index.ById.ContainsKey(30) &&
              !index.ById.ContainsKey(31),
            "usn delete removes subtree");
        Check(result.Deleted == 2, "usn delete counted");
        Check(index.Root!.TotalAllocated ==
              index.ById[11].Allocated + index.ById[12].Allocated +
              index.ById[20].Allocated,
            "usn rollup after delta");
    }

    private static void TestUsnRecordParse()
    {
        string name = "hello.txt";
        int nameBytes = name.Length * 2;
        int length = 60 + nameBytes;
        length = (length + 7) & ~7;
        var buf = new byte[8 + length];
        BitConverter.GetBytes(9999L).CopyTo(buf, 0); // next USN
        int pos = 8;
        BitConverter.GetBytes((uint)length).CopyTo(buf, pos);
        BitConverter.GetBytes((ushort)2).CopyTo(buf, pos + 4);
        BitConverter.GetBytes(42L | (3L << 48)).CopyTo(buf, pos + 8);
        BitConverter.GetBytes(10L).CopyTo(buf, pos + 16);
        BitConverter.GetBytes(5555L).CopyTo(buf, pos + 24);
        BitConverter.GetBytes(UsnReason.FileCreate)
            .CopyTo(buf, pos + 40);
        BitConverter.GetBytes((ushort)nameBytes).CopyTo(buf, pos + 56);
        BitConverter.GetBytes((ushort)60).CopyTo(buf, pos + 58);
        Encoding.Unicode.GetBytes(name).CopyTo(buf, pos + 60);
        List<UsnRecord> parsed =
            UsnJournal.ParseRecords(buf, 8, buf.Length);
        Check(parsed.Count == 1, "usn parse count");
        Check(parsed[0].Id == 42, "usn parse id masks sequence");
        Check(parsed[0].ParentId == 10, "usn parse parent");
        Check(parsed[0].Name == name, "usn parse name");
        Check(parsed[0].Usn == 5555, "usn parse usn");
    }

    private static void TestJournalWrapValidation()
    {
        var current = new UsnJournalData
        {
            JournalId = 7, FirstUsn = 1000, NextUsn = 5000,
            LowestValidUsn = 1000,
        };
        Check(UsnJournal.Validate(7, 3000, current) == null,
            "journal valid position ok");
        Check(UsnJournal.Validate(7, 500, current) != null,
            "journal wrapped rejected");
        Check(UsnJournal.Validate(9, 3000, current) != null,
            "journal reset id rejected");
        Check(UsnJournal.Validate(7, 9000, current) != null,
            "journal future usn rejected");
        Check(UsnJournal.Validate(0, 0, current) != null,
            "journal no position rejected");
    }

    private static void TestIndexAgeDisplay()
    {
        DateTime now = DateTime.UtcNow;
        Check(IndexMeta.FormatAge(TimeSpan.FromSeconds(5)) ==
            "just now", "age seconds");
        Check(IndexMeta.FormatAge(TimeSpan.FromMinutes(12)) ==
            "12m old", "age minutes");
        Check(IndexMeta.FormatAge(TimeSpan.FromHours(3)) ==
            "3.0h old", "age hours");
        Check(IndexMeta.FormatAge(TimeSpan.FromDays(2)) ==
            "2.0d old", "age days");
        var cached = new IndexMeta
        {
            Source = "cache", SavedUtc = now.AddHours(-2),
        };
        Check(cached.IsStale(now), "cached unrefreshed is stale");
        Check(cached.StatusLine(now).Contains("2.0h old"),
            "status line shows age");
        var diff = new IndexMeta
        {
            Source = "differential",
            SavedUtc = now.AddMinutes(-1),
            LastRefreshUtc = now,
            LastDeltaCreated = 3, LastDeltaDeleted = 1,
        };
        Check(!diff.IsStale(now), "differential not stale");
        Check(diff.StatusLine(now).Contains("USN delta (+3 -1"),
            "status line shows delta");
    }

    private static void SeedCache(string dir, ulong journalId,
        long nextUsn)
    {
        IndexPersistence.Save(dir, SyntheticIndex(),
            new ScanStats { Drive = "C", RecordsRead = 4 },
            new IndexMeta
            {
                Drive = "C",
                SavedUtc = DateTime.UtcNow.AddHours(-1),
                JournalId = journalId, NextUsn = nextUsn,
                Source = "scan",
            });
    }

    private static void TestCacheLoadDifferential()
    {
        string dir = TempDir();
        SeedCache(dir, 7, 3000);
        IndexStore.ClearForTests();
        IndexStore.PersistenceDirOverride = dir;
        int scans = 0;
        IndexStore.ScannerOverride = (drive, progress) =>
        {
            scans++;
            return (SyntheticIndex(),
                new ScanStats { Drive = drive });
        };
        IndexStore.JournalOverride = drive => new UsnJournalData
        {
            JournalId = 7, FirstUsn = 1000, NextUsn = 4000,
            LowestValidUsn = 1000,
        };
        IndexStore.DeltaOverride = (drive, journalId, start) =>
            (new List<UsnRecord>
            {
                new UsnRecord { Id = 20, ParentId = 10,
                    Name = "caught-up.mkv",
                    Reason = UsnReason.FileCreate },
            }, 4000L);
        IndexStore.SizeProbeOverride =
            e => (4096L, 100L, DateTime.UtcNow);
        var (index, _) = IndexStore.ScanAsync("C")
            .GetAwaiter().GetResult();
        Check(scans == 0, "cache load skips full scan");
        Check(index.ById.ContainsKey(20),
            "cache differential applied on load");
        IndexMeta? meta = IndexStore.TryGetMeta("C");
        Check(meta != null && meta.Source == "differential",
            "cache meta differential");
        Check(meta!.NextUsn == 4000,
            "cache journal position advanced");
        // Live refresh with empty delta stays current.
        IndexStore.DeltaOverride = (drive, journalId, start) =>
            (new List<UsnRecord>(), 4000L);
        Check(IndexStore.RefreshAsync("C")
            .GetAwaiter().GetResult(), "live refresh ok");
        IndexStore.ClearForTests();
        Directory.Delete(dir, true);
    }

    private static void TestCacheWrapFallbackRescan()
    {
        string dir = TempDir();
        SeedCache(dir, 7, 500); // saved USN behind FirstUsn
        IndexStore.ClearForTests();
        IndexStore.PersistenceDirOverride = dir;
        int scans = 0;
        IndexStore.ScannerOverride = (drive, progress) =>
        {
            scans++;
            return (SyntheticIndex(),
                new ScanStats { Drive = drive });
        };
        IndexStore.JournalOverride = drive => new UsnJournalData
        {
            JournalId = 7, FirstUsn = 1000, NextUsn = 4000,
            LowestValidUsn = 1000,
        };
        IndexStore.DeltaOverride = (drive, journalId, start) =>
            (new List<UsnRecord>(), 4000L);
        var (index, _) = IndexStore.ScanAsync("C")
            .GetAwaiter().GetResult();
        Check(scans == 1, "journal wrap forces full rescan");
        IndexMeta? meta = IndexStore.TryGetMeta("C");
        Check(meta != null &&
              meta.Source == "journal-wrap-rescan",
            "wrap fallback said in meta");
        Check(meta!.StatusLine(DateTime.UtcNow)
            .Contains("wrapped"), "wrap status line plain");
        Check(index.Entries.Count == 4, "wrap rescan index live");
        IndexStore.ClearForTests();
        Directory.Delete(dir, true);
    }

    private static void TestShellLayoutBuild7()
    {
        ShellLayout.Shell shell =
            ShellLayout.Compute(1520, 900, 0.24);
        Check(shell.TopBar.X == 0 && shell.TopBar.Y == 0 &&
              shell.TopBar.W == 1520 &&
              shell.TopBar.H == ShellLayout.TopBarHeight,
            "build7 top bar full width");
        Check(shell.Tabs.X == 0,
            "build7 tabs start far left");
        Check(shell.Tabs.Y == ShellLayout.TopBarHeight,
            "build7 tabs below top bar");
        Check(shell.Details.Y == ShellLayout.TopBarHeight &&
              shell.Details.Right <= 1520 + 6,
            "build7 details below top bar");
        ShellLayout.TopItems it =
            ShellLayout.ComputeTopItems(1520);
        Check(it.Title.X == 10, "build7 title left in top bar");
        Check(it.TinyU.W == ShellLayout.TinyUSize &&
              it.TinyU.Right == 1520 - 8,
            "build7 tiny U upper right");
        Check(it.Scan.Right <= it.NewQuad.X &&
              it.NewQuad.Right <= it.NewSearch.X &&
              it.NewSearch.Right <= it.NewTreeSize.X &&
              it.NewTreeSize.Right <= it.Appearance.X &&
              it.Appearance.Right <= it.Stats.X &&
              it.Stats.Right <= it.TinyU.X,
            "build7 top items flow no overlap");
        Check(ShellLayout.StatsVisible(1520),
            "build7 stats visible wide");
        Check(!ShellLayout.StatsVisible(900),
            "build7 stats hides narrow");
        ShellLayout.TopItems narrow =
            ShellLayout.ComputeTopItems(900);
        Check(narrow.TinyU.X >= narrow.Appearance.Right,
            "build7 tiny U never overlaps buttons");
    }

    private static void TestJumpTargets()
    {
        Check(JumpTargets.ShowForDrive("C"), "jump shown on C");
        Check(JumpTargets.ShowForDrive("c"), "jump shown on c");
        Check(!JumpTargets.ShowForDrive("D"),
            "jump hidden on D");
        Check(JumpTargets.ShowForPath(
            "C:\\Users\\llm_development"),
            "jump shown C path");
        Check(!JumpTargets.ShowForPath("D:\\stuff"),
            "jump hidden D path");
        Check(!JumpTargets.ShowForPath(null),
            "jump hidden null path");
        Check(JumpTargets.ProjectsPath ==
              "C:\\Users\\llm_development",
            "jump projects path");
        Check(JumpTargets.DesktopPath(
                  "C:\\Users\\llm_development\\Desktop") ==
              "C:\\Users\\llm_development\\Desktop",
            "jump desktop special folder");
        Check(JumpTargets.DesktopPath("") ==
              "C:\\Users\\llm_development\\Desktop",
            "jump desktop fallback");
    }
}
