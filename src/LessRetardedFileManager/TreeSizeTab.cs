using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// TreeSize tab: the treesize app folded into LRFM, running on
// the shared MFT index (no slow directory walk, no rescan).
// Whole drive by default; WinDirStat layout: treemap top-left,
// clicked folder top-right, full-width lists below with tabs
// for largest files (top 500), biggest folders, file types.
public sealed class TreeSizeTab : UserControl
{
    public string Drive { get; private set; } = "C";
    public string ColorHex { get; set; } = "#6D4C9F";
    public string CustomTitle { get; set; } = "";
    public event Action<Entry?>? SelectionChanged;
    public event Action<string>? TitleChanged;
    public event Action<string>? ScanRequested;

    private Entry? _root;
    private readonly Label _headline = new Label();
    private readonly Button _scanButton = HouseTheme.FlatButton("* SCAN DRIVE *", 16f);
    private readonly Button _upButton = HouseTheme.FlatButton("UP", 13f);
    private readonly Label _rootLabel = new Label();
    private readonly TreemapControl _treemap = new TreemapControl();
    private readonly ListView _folderList = new ListView();
    private readonly TabControl _lists = new TabControl();
    private readonly ListView _largest = new ListView();
    private readonly ListView _folders = new ListView();
    private readonly ListView _types = new ListView();
    private List<Entry> _largestRows = new List<Entry>();
    private List<Entry> _folderRows = new List<Entry>();
    private List<FileTypeStat> _typeRows = new List<FileTypeStat>();
    private List<Entry> _childRows = new List<Entry>();

    public bool IsAll => AllDrives.IsAll(Drive);

    public TreeSizeTab(TabSessionState state)
    {
        Drive = AllDrives.IsAll(state.Drive)
            ? AllDrives.Key : IndexStore.NormalizeDrive(state.Drive);
        ColorHex = state.ColorHex;
        CustomTitle = state.Title == "TREESIZE" ? "" : state.Title;
        BackColor = HouseTheme.Wash;
        Build();
        IndexStore.IndexReady += OnIndexReady;
        Disposed += (s, e) => IndexStore.IndexReady -= OnIndexReady;
        string rootPath = state.Paths.Count > 0 ? state.Paths[0] : "";
        RefreshFromIndex(rootPath);
        Resize += (s, e) => LayoutTab();
        LayoutTab();
    }

    public string TabTitle =>
        !string.IsNullOrWhiteSpace(CustomTitle) ? CustomTitle
        : IsAll ? "TREESIZE ALL DRIVES"
        : "TREESIZE " + Drive + ":";

    public TabSessionState CaptureState()
    {
        TabSessionState state = TabSessionState.TreeSize(
            Drive, _root == null || _root.Path == "ALL"
                ? "" : _root.Path);
        state.Title = TabTitle;
        state.ColorHex = ColorHex;
        return state;
    }

    private void OnIndexReady(string drive)
    {
        if (!IsAll && !string.Equals(drive, Drive,
                StringComparison.OrdinalIgnoreCase))
            return;
        if (IsDisposed) return;
        if (InvokeRequired)
            BeginInvoke(new Action(() => RefreshFromIndex(_root?.Path ?? "")));
        else RefreshFromIndex(_root?.Path ?? "");
    }

    private void Build()
    {
        _headline.ForeColor = HouseTheme.Fore;
        _headline.Font = HouseTheme.HouseFont(25f);
        _headline.AutoSize = false;
        Controls.Add(_headline);

        _scanButton.BackColor = HouseTheme.Accent;
        _scanButton.ForeColor = HouseTheme.AccentText;
        _scanButton.Click += (s, e) => ScanRequested?.Invoke(Drive);
        Controls.Add(_scanButton);

        _upButton.Click += (s, e) =>
        {
            if (_root == null) return;
            // ALL: up from a drive root returns to whole computer.
            if (IsAll && _root.Path.Length == 3 &&
                _root.Path.EndsWith(":\\"))
            {
                RefreshFromIndex("");
                return;
            }
            string owner = _root.Path.Length > 0
                ? _root.Path.Substring(0, 1) : Drive;
            if (IndexStore.TryGet(owner, out SearchIndex? index, out _) &&
                index != null && _root != index.Root &&
                index.ById.TryGetValue(_root.ParentId, out Entry? parent))
                ShowRoot(parent);
        };
        Controls.Add(_upButton);

        _rootLabel.ForeColor = HouseTheme.Muted;
        _rootLabel.Font = HouseTheme.MonoFont(10.5f);
        _rootLabel.AutoSize = false;
        Controls.Add(_rootLabel);

        _treemap.TileClicked += entry =>
        {
            SelectionChanged?.Invoke(entry);
            if (entry.IsDirectory) ShowRoot(entry);
            else ShowContaining(entry);
        };
        Controls.Add(_treemap);

        StyleList(_folderList);
        _folderList.Columns.Add("Folder contents", 300);
        _folderList.Columns.Add("Size", 110);
        _folderList.RetrieveVirtualItem += (s, e) =>
        {
            Entry entry = _childRows[e.ItemIndex];
            var item = new ListViewItem(
                (entry.IsDirectory ? "[DIR] " : "") + entry.Name);
            item.SubItems.Add(Format.Bytes(entry.TotalAllocated));
            e.Item = item;
        };
        _folderList.DoubleClick += (s, e) =>
        {
            Entry? entry = Selected(_folderList, _childRows);
            if (entry != null && entry.IsDirectory) ShowRoot(entry);
        };
        _folderList.SelectedIndexChanged += (s, e) =>
            SelectionChanged?.Invoke(Selected(_folderList, _childRows));
        Controls.Add(_folderList);

        _lists.Appearance = TabAppearance.FlatButtons;
        _lists.BackColor = HouseTheme.Wash;
        _lists.ForeColor = HouseTheme.Text;
        _lists.Font = HouseTheme.HouseFont(15f);
        HouseTheme.Untheme(_lists);
        AddListPage("LARGEST FILES", _largest,
            new[] { "Name", "Size", "Path" });
        AddListPage("BIGGEST FOLDERS", _folders,
            new[] { "Name", "Size", "Path" });
        AddListPage("FILE TYPES", _types,
            new[] { "Type", "Count", "Size" });
        _largest.RetrieveVirtualItem += (s, e) =>
            e.Item = EntryItem(_largestRows[e.ItemIndex]);
        _folders.RetrieveVirtualItem += (s, e) =>
            e.Item = EntryItem(_folderRows[e.ItemIndex]);
        _types.RetrieveVirtualItem += (s, e) =>
        {
            FileTypeStat stat = _typeRows[e.ItemIndex];
            var item = new ListViewItem(stat.Extension);
            item.SubItems.Add(Format.Count(stat.Count));
            item.SubItems.Add(Format.Bytes(stat.Allocated));
            e.Item = item;
        };
        _largest.SelectedIndexChanged += (s, e) =>
            SelectionChanged?.Invoke(Selected(_largest, _largestRows));
        _folders.SelectedIndexChanged += (s, e) =>
            SelectionChanged?.Invoke(Selected(_folders, _folderRows));
        _folders.DoubleClick += (s, e) =>
        {
            Entry? entry = Selected(_folders, _folderRows);
            if (entry != null) ShowRoot(entry);
        };
        _largest.DoubleClick += (s, e) =>
        {
            Entry? entry = Selected(_largest, _largestRows);
            if (entry != null) ShowContaining(entry);
        };
        Controls.Add(_lists);
    }

    private void AddListPage(string title, ListView list, string[] columns)
    {
        StyleList(list);
        foreach (string column in columns) list.Columns.Add(column, 200);
        var page = new TabPage(title) { BackColor = HouseTheme.Wash };
        list.Dock = DockStyle.Fill;
        page.Controls.Add(list);
        _lists.TabPages.Add(page);
    }

    private static void StyleList(ListView list)
    {
        list.View = View.Details;
        list.VirtualMode = true;
        list.FullRowSelect = true;
        list.BackColor = HouseTheme.Panel;
        list.ForeColor = HouseTheme.Text;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.Font = HouseTheme.MonoFont(10.5f);
        HouseTheme.Untheme(list);
    }

    private static ListViewItem EntryItem(Entry entry)
    {
        var item = new ListViewItem(entry.Name);
        item.SubItems.Add(Format.Bytes(entry.TotalAllocated));
        item.SubItems.Add(entry.Path);
        return item;
    }

    private static Entry? Selected(ListView list, List<Entry> rows)
    {
        if (list.SelectedIndices.Count == 0) return null;
        int i = list.SelectedIndices[0];
        return i >= 0 && i < rows.Count ? rows[i] : null;
    }

    private void LayoutTab()
    {
        int pad = 16;
        int w = Math.Max(300, Width - pad * 2);
        _headline.SetBounds(pad, 8, w - 220, 36);
        _scanButton.SetBounds(pad + w - 210, 8, 210, 40);
        _upButton.SetBounds(pad, 52, 56, 30);
        _rootLabel.SetBounds(pad + 64, 52, w - 64, 30);
        int topY = 90;
        int topH = Math.Max(140, (Height - topY - 16) * 52 / 100);
        int mapW = w * 58 / 100;
        _treemap.SetBounds(pad, topY, mapW, topH);
        _folderList.SetBounds(pad + mapW + 8, topY, w - mapW - 8, topH);
        _lists.SetBounds(pad, topY + topH + 8, w,
            Math.Max(100, Height - topY - topH - 24));
        foreach (ListView list in new[] { _largest, _folders })
        {
            if (list.Columns.Count < 3) continue;
            int inner = Math.Max(300, w - 24);
            list.Columns[0].Width = inner * 30 / 100;
            list.Columns[1].Width = inner * 14 / 100;
            list.Columns[2].Width = inner -
                list.Columns[0].Width - list.Columns[1].Width;
        }
    }

    public void RefreshFromIndex(string rootPath)
    {
        if (IsAll)
        {
            var ready = IndexStore.ReadyIndexes();
            if (ready.Count == 0)
            {
                _headline.Text = "TREESIZE ALL DRIVES: NOT SCANNED YET *";
                _rootLabel.Text = "Hit SCAN. Every drive loads its " +
                    "persisted index + USN delta; missing drives scan.";
                _treemap.Show(null);
                return;
            }
            var indexes = ready.Select(r => r.Index).ToList();
            _headline.Text = "TREESIZE ALL DRIVES: " +
                Format.Bytes(indexes.Sum(i => i.TotalAllocated)) +
                " ON DISK *";
            _largestRows = AllDrives.TopFiles(indexes, 500);
            _folderRows = AllDrives.TopFolders(indexes, 500);
            _typeRows = AllDrives.FileTypes(indexes);
            _largest.VirtualListSize = _largestRows.Count;
            _folders.VirtualListSize = _folderRows.Count;
            _types.VirtualListSize = _typeRows.Count;
            Entry allRoot = AllDrives.SyntheticRoot(indexes);
            if (!string.IsNullOrWhiteSpace(rootPath))
            {
                foreach (SearchIndex idx in indexes)
                {
                    Entry? hit = idx.Entries.FirstOrDefault(en =>
                        en.IsDirectory && string.Equals(en.Path,
                            rootPath,
                            StringComparison.OrdinalIgnoreCase));
                    if (hit != null) { allRoot = hit; break; }
                }
            }
            ShowRoot(allRoot);
            _rootLabel.Text += "  |  " + AllDrives.CountsLine(
                ready.Select(r => (r.Drive, r.Index)), Format.Count);
            return;
        }
        if (!IndexStore.TryGet(Drive, out SearchIndex? index, out _) ||
            index == null || index.Root == null)
        {
            _headline.Text = "TREESIZE " + Drive + ": NOT SCANNED YET *";
            _rootLabel.Text = "Hit SCAN. One MFT read, then this tab, " +
                              "search, and every quad pane share it.";
            _treemap.Show(null);
            return;
        }
        _headline.Text = "TREESIZE " + Drive + ": " +
            Format.Bytes(index.TotalAllocated) + " ON DISK *";
        _largestRows = index.TopFiles(500);
        _folderRows = index.TopFolders(500);
        _typeRows = IndexAnalytics.FileTypes(index);
        _largest.VirtualListSize = _largestRows.Count;
        _folders.VirtualListSize = _folderRows.Count;
        _types.VirtualListSize = _typeRows.Count;
        Entry root = index.Root;
        if (!string.IsNullOrWhiteSpace(rootPath))
        {
            Entry? hit = index.Entries.FirstOrDefault(e =>
                e.IsDirectory && string.Equals(e.Path, rootPath,
                    StringComparison.OrdinalIgnoreCase));
            if (hit != null) root = hit;
        }
        ShowRoot(root);
    }

    private void ShowRoot(Entry root)
    {
        _root = root;
        _rootLabel.Text = root.Path + "  (" +
            Format.Bytes(root.TotalAllocated) + ", " +
            Format.Count(root.Children.Count) + " children)";
        _treemap.Show(root);
        _childRows = root.Children
            .OrderByDescending(c => c.TotalAllocated).ToList();
        _folderList.VirtualListSize = _childRows.Count;
        _folderList.Invalidate();
        TitleChanged?.Invoke(TabTitle);
    }

    private void ShowContaining(Entry entry)
    {
        string owner = entry.Path.Length > 0
            ? entry.Path.Substring(0, 1) : Drive;
        if (IndexStore.TryGet(owner, out SearchIndex? index, out _) &&
            index != null &&
            index.ById.TryGetValue(entry.ParentId, out Entry? parent))
            ShowRoot(parent);
    }
}
