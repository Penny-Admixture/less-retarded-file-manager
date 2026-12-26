using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// One tab: a drive, a folder being browsed, and/or a search.
// Browsing and searching both run against the in-RAM MFT index;
// navigation never touches the disk.
public sealed class ExplorerTab : UserControl
{
    // Indexes are shared across every tab type via IndexStore:
    // scan C once, quad/search/treesize are all instant.

    public string Drive { get; private set; } = "C";
    public string ColorHex { get; set; } = "#6D4C9F";
    public string CustomTitle { get; set; } = "";
    public event Action<Entry?>? SelectionChanged;
    public event Action<string>? TitleChanged;

    private SearchIndex? _index;
    private Entry? _folder;
    private List<Entry> _shown = new List<Entry>();
    private readonly Stack<Entry> _back = new Stack<Entry>();
    private readonly Stack<Entry> _forward = new Stack<Entry>();
    private bool _scanning;

    private readonly Label _headline = new Label();
    private readonly Label _stats = new Label();
    private readonly TextBox _search = new TextBox();
    private readonly TextBox _extension = new TextBox();
    private readonly ComboBox _minSize = new ComboBox();
    private readonly ComboBox _sort = new ComboBox();
    private readonly CheckBox _scopeHere = new CheckBox();
    private readonly Button _backButton = HouseTheme.FlatButton("<");
    private readonly Button _forwardButton = HouseTheme.FlatButton(">");
    private readonly Button _upButton = HouseTheme.FlatButton("UP");
    private readonly Panel _crumbs = new Panel();
    private readonly Button _topFiles = HouseTheme.FlatButton("TOP FILES", 13f);
    private readonly Button _topFolders = HouseTheme.FlatButton("TOP FOLDERS", 13f);
    private readonly ListView _results = new ListView();
    private readonly TreemapControl _treemap = new TreemapControl();
    private readonly Label _mapLabel = new Label();

    public bool IsAll => AllDrives.IsAll(Drive);

    public ExplorerTab(string drive)
    {
        Drive = AllDrives.IsAll(drive)
            ? AllDrives.Key : IndexStore.NormalizeDrive(drive);
        BackColor = HouseTheme.Wash;
        Build();
        Resize += (s, e) => LayoutTab();
        IndexStore.IndexReady += OnIndexReady;
        Disposed += (s, e) => IndexStore.IndexReady -= OnIndexReady;
        if (IsAll)
        {
            ShowAllStats();
        }
        else if (IndexStore.TryGet(Drive, out SearchIndex? cached, out ScanStats? stats)
            && cached != null && stats != null)
        {
            _index = cached;
            ShowStats(stats);
            if (_index.Root != null) Navigate(_index.Root, push: false);
        }
        else
        {
            _headline.Text = Drive + ": NOT SCANNED YET *";
            _stats.Text = "Hit SCAN in the top bar. Whole drive index " +
                          "straight out of the Master File Table.";
        }
    }

    public string TabTitle =>
        !string.IsNullOrWhiteSpace(CustomTitle) ? CustomTitle
        : IsAll && _folder == null ? "SEARCH ALL DRIVES"
        : _folder != null && _folder.ParentId >= 0
            ? "SEARCH " + Drive + ": " + _folder.Name
            : "SEARCH " + Drive + ":\\";

    public TabSessionState CaptureState()
    {
        TabSessionState state = TabSessionState.Search(
            Drive, CurrentPath, Query);
        state.Title = TabTitle;
        state.ColorHex = ColorHex;
        return state;
    }

    private void OnIndexReady(string drive)
    {
        if (IsDisposed) return;
        if (IsAll)
        {
            void ApplyAll()
            {
                ShowAllStats();
                RefreshResults();
            }
            if (InvokeRequired) BeginInvoke(new Action(ApplyAll));
            else ApplyAll();
            return;
        }
        if (!string.Equals(drive, Drive, StringComparison.OrdinalIgnoreCase))
            return;
        void Apply()
        {
            if (IndexStore.TryGet(Drive, out SearchIndex? index,
                    out ScanStats? stats) && index != null && stats != null
                && _index == null)
            {
                _index = index;
                ShowStats(stats);
                if (_index.Root != null && _folder == null)
                    Navigate(_index.Root, push: false);
            }
        }
        if (InvokeRequired) BeginInvoke(new Action(Apply));
        else Apply();
    }

    public string CurrentPath =>
        _folder?.Path ?? (IsAll ? "" : Drive + ":\\");
    public string Query => _search.Text;

    private void Build()
    {
        _headline.ForeColor = HouseTheme.Fore;
        _headline.Font = HouseTheme.HouseFont(25f);
        _headline.TextAlign = ContentAlignment.MiddleLeft;
        _headline.AutoSize = false;
        Controls.Add(_headline);

        _stats.ForeColor = HouseTheme.Muted;
        _stats.Font = HouseTheme.MonoFont(10.5f);
        _stats.AutoSize = false;
        _stats.TextAlign = ContentAlignment.TopLeft;
        Controls.Add(_stats);

        HouseTheme.StyleTextBox(_search, 18f);
        _search.PlaceholderText = "Search filenames. Instant. Ctrl+F";
        _search.TextChanged += (s, e) => RefreshResults();
        Controls.Add(_search);

        HouseTheme.StyleTextBox(_extension, 15f);
        _extension.PlaceholderText = "ext: mp4";
        _extension.TextChanged += (s, e) => RefreshResults();
        Controls.Add(_extension);

        HouseTheme.StyleCombo(_minSize, 15f);
        _minSize.Items.AddRange(new object[]
            { "any size", ">= 1 MB", ">= 100 MB", ">= 1 GB", ">= 10 GB" });
        _minSize.SelectedIndex = 0;
        _minSize.SelectedIndexChanged += (s, e) => RefreshResults();
        Controls.Add(_minSize);

        HouseTheme.StyleCombo(_sort, 15f);
        _sort.Items.AddRange(new object[] { "biggest first", "name", "newest" });
        _sort.SelectedIndex = 0;
        _sort.SelectedIndexChanged += (s, e) => RefreshResults();
        Controls.Add(_sort);

        _scopeHere.Text = "this folder only";
        _scopeHere.ForeColor = HouseTheme.Text;
        _scopeHere.Font = HouseTheme.HouseFont(15f);
        _scopeHere.AutoSize = true;
        _scopeHere.CheckedChanged += (s, e) => RefreshResults();
        Controls.Add(_scopeHere);

        _backButton.Click += (s, e) =>
        {
            if (_back.Count == 0 || _folder == null) return;
            _forward.Push(_folder);
            Navigate(_back.Pop(), push: false);
        };
        _forwardButton.Click += (s, e) =>
        {
            if (_forward.Count == 0 || _folder == null) return;
            _back.Push(_folder);
            Navigate(_forward.Pop(), push: false);
        };
        _upButton.Click += (s, e) =>
        {
            if (_index != null && _folder != null &&
                _index.ById.TryGetValue(_folder.ParentId, out Entry? parent))
                Navigate(parent, push: true);
        };
        Controls.Add(_backButton);
        Controls.Add(_forwardButton);
        Controls.Add(_upButton);

        _crumbs.BackColor = HouseTheme.Wash;
        Controls.Add(_crumbs);

        _topFiles.Click += (s, e) => ShowTop(files: true);
        _topFolders.Click += (s, e) => ShowTop(files: false);
        Controls.Add(_topFiles);
        Controls.Add(_topFolders);

        _results.View = View.Details;
        _results.VirtualMode = true;
        _results.FullRowSelect = true;
        _results.BackColor = HouseTheme.Panel;
        _results.ForeColor = HouseTheme.Text;
        _results.BorderStyle = BorderStyle.FixedSingle;
        HouseTheme.Untheme(_results);
        _results.OwnerDraw = true;
        _results.DrawColumnHeader += (s, e) =>
        {
            using var bg = new SolidBrush(HouseTheme.PanelAlt);
            e.Graphics.FillRectangle(bg, e.Bounds);
            using var pen = new Pen(HouseTheme.Border);
            e.Graphics.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y,
                e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "",
                _results.Font, Rectangle.Inflate(e.Bounds, -6, 0),
                HouseTheme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        };
        _results.DrawItem += (s, e) => e.DrawDefault = true;
        _results.DrawSubItem += (s, e) => e.DrawDefault = true;
        _results.Font = HouseTheme.MonoFont(10.5f);
        _results.Columns.Add("Name", 340);
        _results.Columns.Add("Size on disk", 130);
        _results.Columns.Add("Logical", 120);
        _results.Columns.Add("Modified", 150);
        _results.Columns.Add("Path", 560);
        _results.RetrieveVirtualItem += (s, e) =>
        {
            Entry entry = _shown[e.ItemIndex];
            var item = new ListViewItem(
                (entry.IsDirectory ? "[DIR] " : "") + entry.Name);
            item.SubItems.Add(Format.Bytes(entry.TotalAllocated));
            item.SubItems.Add(Format.Bytes(entry.TotalLogical));
            item.SubItems.Add(entry.ModifiedUtc == default
                ? "" : entry.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            item.SubItems.Add(entry.Path);
            e.Item = item;
        };
        _results.SelectedIndexChanged += (s, e) =>
            SelectionChanged?.Invoke(Selected());
        _results.DoubleClick += (s, e) =>
        {
            Entry? entry = Selected();
            if (entry == null) return;
            if (entry.IsDirectory) Navigate(entry, push: true);
            else OpenContaining(entry);
        };
        var menu = new ContextMenuStrip
        {
            BackColor = HouseTheme.Wash,
            ForeColor = HouseTheme.Text,
        };
        menu.Items.Add("Open folder / containing folder", null, (s, e) =>
        {
            Entry? entry = Selected();
            if (entry != null)
            {
                if (entry.IsDirectory) Navigate(entry, push: true);
                else OpenContaining(entry);
            }
        });
        menu.Items.Add("Open in new tab", null, (s, e) =>
        {
            Entry? entry = Selected();
            if (entry != null && entry.IsDirectory)
                OpenInNewTab?.Invoke(
                    entry.Path.Length > 0
                        ? entry.Path.Substring(0, 1) : Drive,
                    entry.Path);
        });
        menu.Items.Add("Copy path", null, (s, e) =>
        {
            Entry? entry = Selected();
            if (entry != null) Clipboard.SetText(entry.Path);
        });
        _results.ContextMenuStrip = menu;
        Controls.Add(_results);

        _mapLabel.ForeColor = HouseTheme.Amber;
        _mapLabel.Font = HouseTheme.HouseFont(15f);
        _mapLabel.TextAlign = ContentAlignment.MiddleLeft;
        _mapLabel.AutoSize = false;
        _mapLabel.Text = "* SIZE MAP *";
        Controls.Add(_mapLabel);

        _treemap.TileClicked += entry =>
        {
            if (entry.IsDirectory) Navigate(entry, push: true);
            else SelectionChanged?.Invoke(entry);
        };
        Controls.Add(_treemap);
    }

    public event Action<string, string>? OpenInNewTab;

    private void LayoutTab()
    {
        int pad = 16;
        int w = Math.Max(240, Width - pad * 2);
        _headline.SetBounds(pad, 8, w, 36);
        _stats.SetBounds(pad, 48, w, 38);
        // Search gets its own full row; filters get theirs. No
        // placeholder ever fights a path for the same pixels.
        _search.SetBounds(pad, 94, w, 36);
        int fy = 140;
        _extension.SetBounds(pad, fy, 110, 32);
        _minSize.SetBounds(pad + 118, fy, 132, 32);
        _sort.SetBounds(pad + 258, fy, 150, 32);
        _scopeHere.SetBounds(pad + 420, fy + 4, 180, 24);
        _topFiles.SetBounds(pad + w - 272, fy, 132, 32);
        _topFolders.SetBounds(pad + w - 132, fy, 132, 32);

        _backButton.SetBounds(pad, 182, 42, 30);
        _forwardButton.SetBounds(pad + 46, 182, 42, 30);
        _upButton.SetBounds(pad + 92, 182, 56, 30);
        _crumbs.SetBounds(pad + 156, 182, Math.Max(80, w - 156), 30);

        int listY = 220;
        int listH = Math.Max(110, (Height - listY - 52) * 55 / 100);
        _results.SetBounds(pad, listY, w, listH);
        LayoutColumns(w);
        _mapLabel.SetBounds(pad, listY + listH + 6, w, 24);
        _treemap.SetBounds(pad, listY + listH + 34, w,
            Math.Max(60, Height - listY - listH - 52));
    }

    // Columns share the real list width; headers never truncate
    // to Siz.../Lo.../Modi... at any window size or DPI.
    private void LayoutColumns(int w)
    {
        if (_results.Columns.Count < 5) return;
        int inner = Math.Max(320, w - 2);
        _results.Columns[0].Width = inner * 30 / 100;
        _results.Columns[1].Width = inner * 13 / 100;
        _results.Columns[2].Width = inner * 12 / 100;
        _results.Columns[3].Width = inner * 15 / 100;
        _results.Columns[4].Width = inner -
            _results.Columns[0].Width - _results.Columns[1].Width -
            _results.Columns[2].Width - _results.Columns[3].Width;
    }

    private void ShowAllStats()
    {
        var ready = IndexStore.ReadyIndexes();
        List<string> drives = IndexStore.ListDrives();
        if (ready.Count == 0)
        {
            _headline.Text = "ALL DRIVES: NOT SCANNED YET *";
            _stats.Text = "Hit SCAN in the top bar. Every drive " +
                "(" + string.Join(", ", drives) + ") loads its " +
                "persisted index + USN delta; missing drives scan.";
            return;
        }
        long files = ready.Sum(r => r.Index.FileCount);
        long folders = ready.Sum(r => r.Index.FolderCount);
        _headline.Text = Format.Count(files + folders) +
            " ENTRIES, " + ready.Count + " OF " + drives.Count +
            " DRIVES *";
        _stats.Text = AllDrives.CountsLine(
            ready.Select(r => (r.Drive, r.Index)), Format.Count) +
            "\nSearch runs across every drive at once; the Path " +
            "column shows which drive each hit lives on.";
    }

    public async Task ScanAsync(Action<string> railStats)
    {
        if (_scanning) return;
        if (IsAll)
        {
            _scanning = true;
            _headline.Text = "LOADING EVERY DRIVE...";
            try
            {
                List<string> failures =
                    await IndexStore.ScanAllAsync((drive, n) =>
                    {
                        if (n % 65536 == 0 && !IsDisposed)
                            BeginInvoke(new Action(() =>
                                railStats(drive + " records\n" +
                                    Format.Count(n))));
                    });
                ShowAllStats();
                if (failures.Count > 0)
                    _stats.Text += "\nFailed: " +
                        string.Join("; ", failures);
                RefreshResults();
                _search.Focus();
            }
            finally { _scanning = false; }
            return;
        }
        if (IndexStore.TryGet(Drive, out SearchIndex? cached,
                out ScanStats? cachedStats) && cached != null &&
            cachedStats != null)
        {
            _index = cached;
            ShowStats(cachedStats);
            if (_index.Root != null && _folder == null)
                Navigate(_index.Root, push: false);
            return;
        }
        _scanning = true;
        _headline.Text = "READING THE MASTER FILE TABLE...";
        _stats.Text = "No folder walking. One raw read of the index " +
                      "NTFS already wrote.";
        try
        {
            var (index, stats) = await IndexStore.ScanAsync(Drive, n =>
            {
                if (n % 65536 == 0 && !IsDisposed)
                    BeginInvoke(new Action(() =>
                        railStats("records\n" + Format.Count(n))));
            });
            _index = index;
            ShowStats(stats);
            railStats("scan\n" + stats.ScanMs.ToString("N0") +
                      " ms\n\nrecords\n" +
                      Format.Count(stats.RecordsRead) +
                      "\n\nfiles\n" + Format.Count(index.FileCount));
            if (index.Root != null && _folder == null)
                Navigate(index.Root, push: false);
            _search.Focus();
        }
        catch (Exception ex)
        {
            _headline.Text = "SCAN FAILED";
            _stats.Text = ex.Message;
        }
        finally { _scanning = false; }
    }

    private void ShowStats(ScanStats s)
    {
        if (_index == null) return;
        double totalMs = s.ScanMs + s.IndexMs;
        _headline.Text = Format.Count(_index.FileCount + _index.FolderCount) +
            " ENTRIES. " + totalMs.ToString("N0") + " MS.";
        _stats.Text =
            Drive + ": " + s.VolumeLabel + "  " +
            Format.Count(_index.FileCount) + " files, " +
            Format.Count(_index.FolderCount) + " folders, " +
            Format.Bytes(_index.TotalAllocated) + " on disk of " +
            Format.Bytes(s.VolumeTotalBytes) + " (" +
            Format.Bytes(s.VolumeFreeBytes) + " free)\n" +
            "MFT read " + Format.Bytes(s.MftBytesRead) + " in " +
            s.ScanMs.ToString("N0") + " ms = " +
            Format.Count((long)(s.RecordsRead / Math.Max(1, s.ScanMs) * 1000)) +
            " records/sec. Index " + s.IndexMs.ToString("N0") +
            " ms. Browsing and search are now pure RAM.";
    }

    public void Navigate(Entry folder, bool push)
    {
        if (push && _folder != null && _folder != folder)
        {
            _back.Push(_folder);
            _forward.Clear();
        }
        _folder = folder;
        // ALL mode: browsing a hit switches to that drive's
        // index; search still spans every drive unless scoped.
        if (IsAll && folder.Path.Length > 0 &&
            IndexStore.TryGet(folder.Path.Substring(0, 1),
                out SearchIndex? owner, out _) && owner != null)
            _index = owner;
        _search.Text = "";
        BuildCrumbs();
        _treemap.Show(folder);
        _mapLabel.Text = "SIZE MAP: " + folder.Path + "  (" +
            Format.Bytes(folder.TotalAllocated) + ")";
        ShowChildren();
        TitleChanged?.Invoke(TabTitle);
        SelectionChanged?.Invoke(folder);
    }

    public void NavigateToPath(string path)
    {
        if (_index == null) return;
        Entry? hit = _index.Entries.FirstOrDefault(e =>
            string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        if (hit != null && hit.IsDirectory) Navigate(hit, push: false);
    }

    private void BuildCrumbs()
    {
        _crumbs.Controls.Clear();
        if (_index == null || _folder == null) return;
        var chain = new List<Entry>();
        Entry? cur = _folder;
        var seen = new HashSet<long>();
        while (cur != null && seen.Add(cur.Id))
        {
            chain.Add(cur);
            if (cur.ParentId < 0) break;
            _index.ById.TryGetValue(cur.ParentId, out cur);
        }
        chain.Reverse();
        int x = 0;
        foreach (Entry e in chain)
        {
            var b = HouseTheme.FlatButton(
                e == _index.Root ? e.Path : e.Name, 14f);
            b.AutoSize = true;
            b.Height = 28;
            b.Location = new Point(x, 1);
            Entry target = e;
            b.Click += (s, ev) => Navigate(target, push: true);
            _crumbs.Controls.Add(b);
            x += b.Width + 4;
        }
    }

    private void ShowChildren()
    {
        if (_folder == null) return;
        _shown = _folder.Children.ToList();
        SearchIndex.SortEntries(_shown, CurrentSort());
        ApplyList();
    }

    private void RefreshResults()
    {
        if (!IsAll && _index == null) return;
        if (_search.Text.Trim().Length == 0 &&
            _extension.Text.Trim().Length == 0 && MinSizeBytes() == 0)
        {
            if (_folder != null) ShowChildren();
            else { _shown = new List<Entry>(); ApplyList(); }
            return;
        }
        var sw = Stopwatch.StartNew();
        _shown = IsAll
            ? AllDrives.Search(
                IndexStore.ReadyIndexes().Select(r => r.Index),
                _search.Text, _extension.Text, MinSizeBytes(),
                CurrentSort(), 5000)
            : _index!.Search(_search.Text, _extension.Text,
                MinSizeBytes(), null, CurrentSort(), 5000);
        if (_scopeHere.Checked && _folder != null)
        {
            string prefix = _folder.Path.TrimEnd('\\') + "\\";
            _shown = _shown.Where(e => e.Path.StartsWith(prefix,
                StringComparison.OrdinalIgnoreCase)).ToList();
        }
        sw.Stop();
        ApplyList();
        _mapLabel.Text = "SIZE MAP: " + (_folder?.Path ?? "") + "   |   " +
            Format.Count(_shown.Count) + " shown, search took " +
            sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms";
    }

    private void ShowTop(bool files)
    {
        if (!IsAll && _index == null) return;
        _search.Text = "";
        _shown = IsAll
            ? (files
                ? AllDrives.TopFiles(
                    IndexStore.ReadyIndexes().Select(r => r.Index), 2000)
                : AllDrives.TopFolders(
                    IndexStore.ReadyIndexes().Select(r => r.Index), 2000))
            : (files ? _index!.TopFiles(2000)
                     : _index!.TopFolders(2000));
        ApplyList();
    }

    private void ApplyList()
    {
        _results.VirtualListSize = _shown.Count;
        _results.Invalidate();
    }

    private long MinSizeBytes()
    {
        switch (_minSize.SelectedIndex)
        {
            case 1: return 1L << 20;
            case 2: return 100L << 20;
            case 3: return 1L << 30;
            case 4: return 10L << 30;
            default: return 0;
        }
    }

    private SortMode CurrentSort()
    {
        switch (_sort.SelectedIndex)
        {
            case 1: return SortMode.NameAsc;
            case 2: return SortMode.DateDesc;
            default: return SortMode.SizeDesc;
        }
    }

    private Entry? Selected()
    {
        if (_results.SelectedIndices.Count == 0) return null;
        int i = _results.SelectedIndices[0];
        return i >= 0 && i < _shown.Count ? _shown[i] : null;
    }

    private void OpenContaining(Entry entry)
    {
        try
        {
            string target = Path.GetDirectoryName(entry.Path) ?? entry.Path;
            Process.Start(new ProcessStartInfo("explorer.exe",
                "/select,\"" + entry.Path + "\"") { UseShellExecute = true });
        }
        catch { /* explorer refused; details pane still has the path */ }
    }

    public void FocusSearch() => _search.Focus();
}
