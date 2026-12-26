using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// Shell transplanted from Less Retarded PowerShell: ghost window,
// owner-drawn color tabs that wrap, cluster buttons, notebook
// side pane repurposed as file details. Monochrome dark kawaii
// transparent plum (Penny 2026-12-23). Build 5 tab types
// (Penny 2026-12-26): Quad four-pane, Search, TreeSize. Default
// session is one of each; multiple Quad tabs allowed. Every tab
// shares one MFT index per drive via IndexStore. Build 6: the
// index persists in LOCALAPPDATA, relaunch loads it instantly,
// USN journal differential catches it up, live refresh on a
// timer and on focus; journal wrap = automatic full rescan.
// Build 7 (Penny 2026-12-26 03:09 EST): left rail flipped to
// a compact horizontal top bar above the tabs, tabs start at
// the far left, and update is the house tiny U in the upper
// right corner like the other apps. Build 8 (Penny
// 2026-12-26 03:14/03:15 EST): goose-qt Tab Colours gallery
// in Appearance (75 exact themes) + ALL / entire-computer
// drive option for search and treesize.
public sealed class MainForm : Form
{
    public const string BuildLabel = "Build 9";
    public static string WindowTitle =>
        "Less Retarded File Manager v" + BinaryUpdate.CurrentVersion +
        " " + BuildLabel;

    private readonly Panel _topBar = new Panel();
    private readonly TabControl _tabs = new PlumTabControl();
    private readonly DetailsPane _details = new DetailsPane();
    private readonly Panel _splitter = new Panel();
    private readonly ComboBox _drive = new ComboBox();
    private readonly Button _scanButton = new Button();
    private readonly Button _newQuadButton = new Button();
    private readonly Button _newSearchButton = new Button();
    private readonly Button _newTreeSizeButton = new Button();
    private readonly Button _updateButton = new Button();
    private readonly Button _appearanceButton = new Button();
    private readonly PictureLabel _title = new PictureLabel();
    private Image? _backgroundPicture;
    private string _backgroundPicturePath = "";
    private readonly Label _stats = new Label();
    private readonly ToolTip _tip = new ToolTip();
    private double _detailsRatio = 0.24;
    private bool _draggingSplitter;
    private readonly List<Panel> _stripCovers = new List<Panel>();
    private readonly System.Windows.Forms.Timer _refreshTimer =
        new System.Windows.Forms.Timer { Interval = 5000 };

    private static string StatePath => AppPaths.StatePath;

    public MainForm()
    {
        Text = WindowTitle;
        try
        {
            using Stream? s = GetType().Assembly
                .GetManifestResourceStream(
                    "LessRetardedFileManager.app.ico");
            if (s != null) Icon = new Icon(s);
        }
        catch { }
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1520, 900);
        MinimumSize = new Size(1120, 640);
        AutoScaleMode = AutoScaleMode.None;
        LoadTheme();
        HouseTheme.ApplyGhostShell(this);
        KeyPreview = true;
        KeyDown += MainForm_KeyDown;

        BuildTopBar();

        _tabs.Multiline = true;
        _tabs.Appearance = TabAppearance.FlatButtons;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.BackColor = HouseTheme.Wash;
        _tabs.ItemSize = new Size(170, 34);
        _tabs.Padding = new Point(14, 5);
        _tabs.ForeColor = HouseTheme.Text;
        _tabs.Font = HouseTheme.HouseFont(16f);
        HouseTheme.Untheme(_tabs);
        _tabs.DrawItem += Tabs_DrawItem;
        _tabs.MouseDown += Tabs_MouseDown;
        _tabs.MouseWheel += (s, e) =>
        {
            if (_tabs.TabPages.Count == 0) return;
            int next = _tabs.SelectedIndex + (e.Delta < 0 ? 1 : -1);
            _tabs.SelectedIndex = Math.Clamp(next, 0, _tabs.TabPages.Count - 1);
        };
        _tabs.SelectedIndexChanged += (s, e) => SyncDetailsColor();
        Controls.Add(_tabs);

        _splitter.BackColor = HouseTheme.Border;
        _splitter.Cursor = Cursors.VSplit;
        _splitter.MouseDown += (s, e) => _draggingSplitter = true;
        _splitter.MouseUp += (s, e) => _draggingSplitter = false;
        _splitter.MouseMove += (s, e) =>
        {
            if (!_draggingSplitter) return;
            int right = ClientSize.Width;
            double ratio = (double)(right - Cursor.Position.X +
                PointToScreen(Point.Empty).X) / Math.Max(1, ClientSize.Width);
            _detailsRatio = Math.Clamp(ratio, 0.15, 0.55);
            LayoutShell();
        };
        Controls.Add(_splitter);
        Controls.Add(_details);

        Resize += (s, e) => LayoutShell();
        FormClosing += (s, e) => SaveState();

        MigrateLegacyState();
        RestoreTabs();
        string? updateStatus = BinaryUpdate.TakeStatus(AppPaths.AppDir);
        if (updateStatus != null)
            Shown += (s, e) => MessageBox.Show(this, updateStatus,
                "Less Retarded File Manager");
        LoadBackgroundPicture(HouseTheme.Current.BackgroundPicturePath);
        _details.Show(null, null);
        LayoutShell();
        IndexStore.IndexReady += OnIndexReadyTopBar;
        FormClosed += (s, e) =>
            IndexStore.IndexReady -= OnIndexReadyTopBar;
        _refreshTimer.Tick += async (s, e) =>
            await RefreshDriveAsync();
        Activated += async (s, e) => await RefreshDriveAsync();
        Shown += async (s, e) =>
        {
            LayoutShell();
            _refreshTimer.Start();
            // Build 6: load persisted index instantly (or one
            // scan the first time), then USN catch-up.
            await ScanDriveAsync(
                _drive.SelectedItem?.ToString() ?? "C");
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        HouseTheme.DarkenTitleBar(this);
    }

    // Build 7: compact horizontal top bar (was the left rail).
    // Title left, then drive, scan/refresh, new-tab buttons,
    // appearance, index stats filling the middle, and the
    // house tiny U update button in the upper right corner.
    public const int TopBarHeight = ShellLayout.TopBarHeight;

    private void BuildTopBar()
    {
        _topBar.BackColor = HouseTheme.Wash;

        var stripe = new Panel
        {
            BackColor = HouseTheme.Accent,
            Height = 3,
        };
        stripe.Name = "stripe";
        _topBar.Controls.Add(stripe);
        _title.Text = "LESS RETARDED FILE MANAGER *";
        _title.ForeColor = HouseTheme.Text;
        _title.Font = HouseTheme.HouseFont(16f);
        _title.AutoSize = false;
        _title.SetPicture(HouseTheme.Current.TextPicturePath);
        _topBar.Controls.Add(_title);

        HouseTheme.StyleCombo(_drive, 14f);
        _drive.Height = 28;
        // Build 8: ALL / entire computer first, C stays default.
        _drive.Items.Add(AllDrives.Key);
        foreach (string letter in IndexStore.ListDrives())
            _drive.Items.Add(letter);
        int cIndex = _drive.Items.IndexOf("C");
        _drive.SelectedIndex = cIndex >= 0 ? cIndex : 1;
        _tip.SetToolTip(_drive,
            "Drive. ALL = entire computer: search and treesize " +
            "across every drive; quad panes stay per-drive.");
        _topBar.Controls.Add(_drive);

        _scanButton.Text = "* SCAN *";
        _scanButton.FlatStyle = FlatStyle.Flat;
        _scanButton.BackColor = HouseTheme.Accent;
        _scanButton.ForeColor = HouseTheme.AccentText;
        _scanButton.Font = HouseTheme.HouseFont(15f);
        _scanButton.FlatAppearance.BorderColor = HouseTheme.AccentText;
        _scanButton.FlatAppearance.BorderSize = 2;
        _scanButton.Cursor = Cursors.Hand;
        _tip.SetToolTip(_scanButton,
            "Load/refresh the index (cached + USN differential). " +
            "Shift-click forces a full MFT rescan.");
        _scanButton.Click += async (s, e) =>
        {
            string drive = _drive.SelectedItem?.ToString() ?? "C";
            bool force = (ModifierKeys & Keys.Shift) != 0;
            bool ready = AllDrives.IsAll(drive)
                ? IndexStore.AllReady() : IndexStore.IsReady(drive);
            if (!force && ready)
                await RefreshDriveAsync(forceUi: true);
            else
                await ScanDriveAsync(drive, force);
        };
        _topBar.Controls.Add(_scanButton);

        StyleTopButton(_newQuadButton, "+ QUAD");
        _newQuadButton.Click += (s, e) => AddTab(
            TabSessionState.Quad(_drive.SelectedItem?.ToString() ?? "C"));
        _topBar.Controls.Add(_newQuadButton);
        StyleTopButton(_newSearchButton, "+ SEARCH");
        _newSearchButton.Click += (s, e) => AddTab(
            TabSessionState.Search(_drive.SelectedItem?.ToString() ?? "C"));
        _topBar.Controls.Add(_newSearchButton);
        StyleTopButton(_newTreeSizeButton, "+ TREESIZE");
        _newTreeSizeButton.Click += (s, e) => AddTab(
            TabSessionState.TreeSize(_drive.SelectedItem?.ToString() ?? "C"));
        _topBar.Controls.Add(_newTreeSizeButton);
        StyleTopButton(_appearanceButton, "* APPEARANCE *");
        _appearanceButton.Click += (s, e) => ShowAppearance();
        _topBar.Controls.Add(_appearanceButton);

        _stats.ForeColor = HouseTheme.Muted;
        _stats.Font = HouseTheme.MonoFont(10f);
        _stats.AutoSize = false;
        _stats.AutoEllipsis = true;
        _stats.TextAlign = ContentAlignment.MiddleLeft;
        _topBar.Controls.Add(_stats);

        // House convention: tiny U, upper right corner, every app.
        bool devMode = SelfUpdate.ResolvedMode() == UpdateMode.Dev;
        _updateButton.Text = "U";
        _updateButton.FlatStyle = FlatStyle.Flat;
        _updateButton.BackColor = HouseTheme.Accent;
        _updateButton.ForeColor = HouseTheme.AccentText;
        _updateButton.Font = HouseTheme.HouseFont(15f);
        _updateButton.FlatAppearance.BorderColor = HouseTheme.AccentSoft;
        _updateButton.FlatAppearance.BorderSize = 2;
        _updateButton.Cursor = Cursors.Hand;
        _tip.SetToolTip(_updateButton, devMode
            ? "U: developer update, git pull, rebuild, restart. Tabs are kept."
            : "U: update from GitHub Releases and restart. Tabs are kept. " +
              "No git, no compiler.");
        _updateButton.Click += (s, e) =>
        {
            SaveState();
            SelfUpdate.TryStart(this);
        };
        _topBar.Controls.Add(_updateButton);
        HouseTheme.RoundButton(_scanButton);
        HouseTheme.RoundButton(_newQuadButton);
        HouseTheme.RoundButton(_newSearchButton);
        HouseTheme.RoundButton(_newTreeSizeButton);
        HouseTheme.RoundButton(_appearanceButton);
        HouseTheme.RoundButton(_updateButton);
        Controls.Add(_topBar);
    }

    private static void StyleTopButton(Button button, string text)
    {
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = HouseTheme.Panel;
        button.ForeColor = HouseTheme.Text;
        button.Font = HouseTheme.HouseFont(14f);
        button.FlatAppearance.BorderColor = HouseTheme.Accent;
        button.FlatAppearance.BorderSize = 2;
        button.Cursor = Cursors.Hand;
    }

    // One index per drive feeds every tab type. Build 6:
    // persisted cache loads instantly, USN differential
    // catches up, journal wrap falls back to full rescan.
    private async System.Threading.Tasks.Task ScanDriveAsync(
        string drive, bool forceRescan = false)
    {
        _stats.Text = forceRescan
            ? "full rescan " + drive + ": ..."
            : "loading index " + drive + ": ...";
        try
        {
            if (AllDrives.IsAll(drive))
            {
                List<string> failures = await IndexStore.ScanAllAsync(
                    (d, n) =>
                    {
                        if (n % 65536 == 0 && !IsDisposed)
                            BeginInvoke(new Action(() =>
                                _stats.Text = d + " records " +
                                    Format.Count(n)));
                    }, forceRescan);
                UpdateTopStats(drive);
                if (failures.Count > 0)
                    _stats.Text += " | failed: " +
                        string.Join("; ", failures);
                return;
            }
            await IndexStore.ScanAsync(drive, n =>
            {
                if (n % 65536 == 0 && !IsDisposed)
                    BeginInvoke(new Action(() =>
                        _stats.Text = "records " + Format.Count(n)));
            }, forceRescan);
            UpdateTopStats(drive);
        }
        catch (Exception ex)
        {
            _stats.Text = "SCAN FAILED " + ex.Message;
        }
    }

    private async System.Threading.Tasks.Task RefreshDriveAsync(
        bool forceUi = false)
    {
        string drive = _drive.SelectedItem?.ToString() ?? "C";
        if (AllDrives.IsAll(drive))
        {
            await IndexStore.RefreshAllAsync();
        }
        else
        {
            if (!IndexStore.IsReady(drive)) return;
            await IndexStore.RefreshAsync(drive);
        }
        if (!IsDisposed) UpdateTopStats(drive);
    }

    private void OnIndexReadyTopBar(string drive)
    {
        if (IsDisposed) return;
        string selected = _drive.SelectedItem?.ToString() ?? "C";
        if (!AllDrives.IsAll(selected) && !string.Equals(drive,
                selected, StringComparison.OrdinalIgnoreCase)) return;
        if (InvokeRequired)
            BeginInvoke(new Action(() => UpdateTopStats(selected)));
        else
            UpdateTopStats(selected);
    }

    private void UpdateTopStats(string drive)
    {
        if (AllDrives.IsAll(drive))
        {
            var ready = IndexStore.ReadyIndexes();
            if (ready.Count == 0) return;
            _scanButton.Text = "* REFRESH *";
            _stats.Text = "ALL: " + AllDrives.CountsLine(
                ready.Select(r => (r.Drive, r.Index)),
                Format.Count);
            _tip.SetToolTip(_stats, _stats.Text);
            return;
        }
        if (!IndexStore.TryGet(drive, out SearchIndex? index,
                out ScanStats? stats) || index == null ||
            stats == null)
            return;
        IndexMeta? meta = IndexStore.TryGetMeta(drive);
        _scanButton.Text = "* REFRESH *";
        _stats.Text =
            (meta?.StatusLine(DateTime.UtcNow) ?? "index: ready") +
            " | files " + Format.Count(index.FileCount) +
            " folders " + Format.Count(index.FolderCount) +
            " records " + Format.Count(stats.RecordsRead) +
            " scan " + stats.ScanMs.ToString("N0") + " ms";
        _tip.SetToolTip(_stats, _stats.Text);
    }

    private void LoadTheme()
    {
        try
        {
            if (File.Exists(AppPaths.ThemePath))
            {
                ThemeSettings? settings = ThemeSettings.Deserialize(
                    File.ReadAllText(AppPaths.ThemePath));
                if (settings != null) HouseTheme.Apply(settings);
            }
        }
        catch { /* plum default stands */ }
    }

    private void SaveTheme()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppDir);
            File.WriteAllText(AppPaths.ThemePath,
                HouseTheme.Current.Serialize());
        }
        catch { }
    }

    private void ShowAppearance()
    {
        ThemeSettings before = ThemeSettings.Deserialize(
            HouseTheme.Current.Serialize()) ?? ThemeSettings.HousePlum();
        using var dialog = new ThemeDialog(before, ApplyThemeLive);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            ApplyThemeLive(dialog.Result);
            SaveTheme();
        }
        else
        {
            ApplyThemeLive(before);
        }
    }

    // Live preview + final apply: opacity, palette, picture
    // text on the top-bar title, picture background behind the
    // shell. Existing controls recolor by walking the tree and
    // remapping the previous palette onto the new one.
    private void ApplyThemeLive(ThemeSettings settings)
    {
        var oldMap = new Dictionary<int, Color>
        {
            [HouseTheme.Wash.ToArgb()] = TabColors.Parse(settings.BackgroundHex),
            [HouseTheme.Panel.ToArgb()] = TabColors.Parse(settings.PanelHex),
            [HouseTheme.Text.ToArgb()] = TabColors.Parse(settings.ForegroundHex),
            [HouseTheme.Accent.ToArgb()] = TabColors.Parse(settings.AccentHex),
        };
        HouseTheme.Apply(settings);
        Opacity = settings.Opacity;
        BackColor = HouseTheme.Wash;
        _topBar.BackColor = HouseTheme.Wash;
        _tabs.BackColor = HouseTheme.Wash;
        _splitter.BackColor = HouseTheme.Border;
        _title.ForeColor = HouseTheme.Text;
        _title.SetPicture(settings.TextPicturePath);
        LoadBackgroundPicture(settings.BackgroundPicturePath);
        RecolorTree(this, oldMap);
        _tabs.Invalidate();
        Invalidate(true);
    }

    private static void RecolorTree(Control root,
        Dictionary<int, Color> oldMap)
    {
        foreach (Control c in root.Controls)
        {
            if (oldMap.TryGetValue(c.BackColor.ToArgb(), out Color bg))
                c.BackColor = bg;
            if (oldMap.TryGetValue(c.ForeColor.ToArgb(), out Color fg))
                c.ForeColor = fg;
            RecolorTree(c, oldMap);
        }
    }

    private void LoadBackgroundPicture(string? path)
    {
        path ??= "";
        if (string.Equals(path, _backgroundPicturePath,
                StringComparison.OrdinalIgnoreCase)) return;
        _backgroundPicturePath = path;
        _backgroundPicture?.Dispose();
        _backgroundPicture = null;
        try
        {
            if (path.Length > 0 && File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite);
                using Image loaded = Image.FromStream(stream);
                _backgroundPicture = new Bitmap(loaded);
            }
        }
        catch { _backgroundPicture = null; }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        if (_backgroundPicture == null) return;
        switch (HouseTheme.Current.BackgroundFit)
        {
            case PictureFit.Tile:
                using (var brush = new TextureBrush(
                           _backgroundPicture,
                           System.Drawing.Drawing2D.WrapMode.Tile))
                    e.Graphics.FillRectangle(brush, ClientRectangle);
                break;
            case PictureFit.Center:
                e.Graphics.DrawImage(_backgroundPicture,
                    (Width - _backgroundPicture.Width) / 2,
                    (Height - _backgroundPicture.Height) / 2);
                break;
            default:
                e.Graphics.DrawImage(_backgroundPicture, ClientRectangle);
                break;
        }
    }

    private void LayoutShell()
    {
        ShellLayout.Shell shell = ShellLayout.Compute(
            ClientSize.Width, ClientSize.Height, _detailsRatio);
        _topBar.SetBounds(shell.TopBar.X, shell.TopBar.Y,
            shell.TopBar.W, shell.TopBar.H);
        _tabs.SetBounds(shell.Tabs.X, shell.Tabs.Y,
            shell.Tabs.W, shell.Tabs.H);
        _splitter.SetBounds(shell.Splitter.X, shell.Splitter.Y,
            shell.Splitter.W, shell.Splitter.H);
        _details.SetBounds(shell.Details.X, shell.Details.Y,
            shell.Details.W, shell.Details.H);
        LayoutTopBar();
        UpdateStripCovers();
    }

    private static void Place(Control c, ShellLayout.Rect r) =>
        c.SetBounds(r.X, r.Y, r.W, r.H);

    private void LayoutTopBar()
    {
        foreach (Control c in _topBar.Controls)
            if (c.Name == "stripe")
                c.SetBounds(0, TopBarHeight - 3, _topBar.Width, 3);
        ShellLayout.TopItems it =
            ShellLayout.ComputeTopItems(_topBar.Width);
        Place(_title, it.Title);
        Place(_drive, it.Drive);
        Place(_scanButton, it.Scan);
        Place(_newQuadButton, it.NewQuad);
        Place(_newSearchButton, it.NewSearch);
        Place(_newTreeSizeButton, it.NewTreeSize);
        Place(_appearanceButton, it.Appearance);
        Place(_stats, it.Stats);
        _stats.Visible = ShellLayout.StatsVisible(_topBar.Width);
        Place(_updateButton, it.TinyU);
    }

    // Plum covers over the native white tab-strip background
    // right of the tabs on each wrapped row.
    private void UpdateStripCovers()
    {
        var rows = new Dictionary<int, (int Right, int Height)>();
        for (int i = 0; i < _tabs.TabPages.Count; i++)
        {
            Rectangle r = _tabs.GetTabRect(i);
            if (!rows.TryGetValue(r.Top, out var cur) || r.Right > cur.Right)
                rows[r.Top] = (r.Right, r.Height);
        }
        while (_stripCovers.Count < rows.Count)
        {
            var cover = new Panel { BackColor = HouseTheme.Wash };
            _stripCovers.Add(cover);
            Controls.Add(cover);
        }
        int idx = 0;
        foreach (var row in rows.OrderBy(kv => kv.Key))
        {
            Panel cover = _stripCovers[idx++];
            cover.Visible = true;
            cover.SetBounds(_tabs.Left + row.Value.Right, _tabs.Top + row.Key,
                Math.Max(0, _tabs.Width - row.Value.Right),
                row.Value.Height);
            cover.BringToFront();
        }
        for (; idx < _stripCovers.Count; idx++)
            _stripCovers[idx].Visible = false;
    }

    private ExplorerTab? CurrentSearchTab() =>
        _tabs.SelectedTab?.Controls.OfType<ExplorerTab>().FirstOrDefault();

    private string TopDrive =>
        _drive.SelectedItem?.ToString() ?? "C";

    // Create one tab of any type from session state. Quad tabs
    // are unlimited: Penny switches between several four-pane
    // layouts, each keeping its own pane paths.
    private TabPage AddTab(TabSessionState state, bool select = true)
    {
        state.Normalize();
        if (string.IsNullOrWhiteSpace(state.ColorHex) ||
            state.ColorHex == "#6D4C9F")
            state.ColorHex = TabColors.PickUnused(
                _tabs.TabPages.Cast<TabPage>()
                    .Select(p => p.Tag as string ?? ""));
        var page = new TabPage(state.Title)
        {
            BackColor = HouseTheme.Wash,
            Tag = state.ColorHex,
        };
        Control content;
        switch (state.Kind)
        {
            case TabKind.Search:
            {
                var tab = new ExplorerTab(state.Drive)
                {
                    Dock = DockStyle.Fill,
                    ColorHex = state.ColorHex,
                    CustomTitle = state.Title.StartsWith("SEARCH")
                        ? "" : state.Title,
                };
                tab.TitleChanged += title => page.Text = title;
                tab.SelectionChanged += entry =>
                {
                    if (_tabs.SelectedTab == page)
                        _details.Show(entry, null);
                };
                tab.OpenInNewTab += (d, path) =>
                {
                    AddTab(TabSessionState.Search(d, path));
                    _ = ScanDriveAsync(d);
                };
                page.Text = tab.TabTitle;
                string path = state.Paths.Count > 0 ? state.Paths[0] : "";
                if (path.Length > 3)
                {
                    _ = ScanDriveAsync(state.Drive).ContinueWith(_ =>
                    {
                        if (!IsDisposed)
                            BeginInvoke(new Action(() =>
                                tab.NavigateToPath(path)));
                    });
                }
                content = tab;
                break;
            }
            case TabKind.TreeSize:
            {
                var tab = new TreeSizeTab(state) { Dock = DockStyle.Fill };
                tab.TitleChanged += title => page.Text = title;
                tab.SelectionChanged += entry =>
                {
                    if (_tabs.SelectedTab == page)
                        _details.Show(entry, null);
                };
                tab.ScanRequested += drive => _ = ScanDriveAsync(drive);
                page.Text = tab.TabTitle;
                content = tab;
                break;
            }
            default:
            {
                var tab = new QuadTab(state) { Dock = DockStyle.Fill };
                tab.TitleChanged += title => page.Text = title;
                tab.SelectionChanged += entry =>
                {
                    if (_tabs.SelectedTab == page)
                        _details.Show(entry, null);
                };
                page.Text = tab.TabTitle;
                content = tab;
                break;
            }
        }
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
        if (select) _tabs.SelectedTab = page;
        SyncDetailsColor();
        UpdateStripCovers();
        return page;
    }

    private TabSessionState? CapturePage(TabPage page)
    {
        foreach (Control c in page.Controls)
        {
            switch (c)
            {
                case QuadTab quad: return quad.CaptureState();
                case ExplorerTab search: return search.CaptureState();
                case TreeSizeTab tree: return tree.CaptureState();
            }
        }
        return null;
    }

    private void SetPageColor(TabPage page, string hex)
    {
        page.Tag = hex;
        foreach (Control c in page.Controls)
        {
            switch (c)
            {
                case QuadTab quad: quad.ColorHex = hex; break;
                case ExplorerTab search: search.ColorHex = hex; break;
                case TreeSizeTab tree: tree.ColorHex = hex; break;
            }
        }
    }

    private void RenameTab(TabPage page)
    {
        using var dialog = new Form
        {
            Text = "Rename tab",
            Size = new Size(420, 170),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = HouseTheme.Wash,
            ForeColor = HouseTheme.Text,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
        };
        var box = new TextBox { Text = page.Text };
        HouseTheme.StyleTextBox(box, 17f);
        box.SetBounds(16, 20, 372, 36);
        var ok = HouseTheme.FlatButton("RENAME", 16f);
        ok.SetBounds(16, 72, 180, 40);
        ok.DialogResult = DialogResult.OK;
        var cancel = HouseTheme.FlatButton("CANCEL", 16f);
        cancel.SetBounds(208, 72, 180, 40);
        cancel.DialogResult = DialogResult.Cancel;
        dialog.Controls.Add(box);
        dialog.Controls.Add(ok);
        dialog.Controls.Add(cancel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string title = box.Text.Trim();
        if (title.Length == 0) return;
        page.Text = title;
        foreach (Control c in page.Controls)
        {
            switch (c)
            {
                case QuadTab quad: quad.CustomTitle = title; break;
                case ExplorerTab search: search.CustomTitle = title; break;
                case TreeSizeTab tree: tree.CustomTitle = title; break;
            }
        }
        SaveState();
    }

    private void CloseTab(TabPage page)
    {
        _tabs.TabPages.Remove(page);
        page.Dispose();
        if (_tabs.TabPages.Count == 0)
            AddTab(TabSessionState.Quad(TopDrive));
        UpdateStripCovers();
    }

    // LRP Tabs_DrawItem transplant: selected full color, unselected
    // muted blend toward wash, luminance text, ghost outline.
    private void Tabs_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _tabs.TabPages.Count) return;
        TabPage page = _tabs.TabPages[e.Index];
        Rectangle rect = e.Bounds;
        bool selected = _tabs.SelectedIndex == e.Index;
        Color tab = TabColors.Parse(page.Tag as string);
        Color fill = selected ? tab
            : TabColors.Blend(tab, HouseTheme.Wash, 0.78);
        using (var b = new SolidBrush(fill))
            e.Graphics.FillRectangle(b, rect);
        using (var outline = new Pen(selected
            ? HouseTheme.AccentSoft : HouseTheme.GhostOutline))
            e.Graphics.DrawRectangle(outline, rect.X, rect.Y,
                rect.Width - 1, rect.Height - 1);
        TextRenderer.DrawText(e.Graphics, page.Text, e.Font, rect,
            TabColors.TextOn(fill),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private void Tabs_MouseDown(object? sender, MouseEventArgs e)
    {
        for (int i = 0; i < _tabs.TabPages.Count; i++)
        {
            if (!_tabs.GetTabRect(i).Contains(e.Location)) continue;
            TabPage page = _tabs.TabPages[i];
            if (e.Button == MouseButtons.Left)
            {
                _tabs.SelectedIndex = i;
                CurrentSearchTab()?.FocusSearch();
            }
            else if (e.Button == MouseButtons.Middle)
            {
                CloseTab(page);
            }
            else if (e.Button == MouseButtons.Right)
            {
                ShowTabMenu(page, e.Location);
            }
            return;
        }
    }

    private void ShowTabMenu(TabPage page, Point location)
    {
        var menu = new ContextMenuStrip
        {
            BackColor = HouseTheme.Wash,
            ForeColor = HouseTheme.Text,
        };
        menu.Items.Add("New Quad Tab", null, (s, e) =>
            AddTab(TabSessionState.Quad(TopDrive)));
        menu.Items.Add("New Search Tab", null, (s, e) =>
            AddTab(TabSessionState.Search(TopDrive)));
        menu.Items.Add("New TreeSize Tab", null, (s, e) =>
            AddTab(TabSessionState.TreeSize(TopDrive)));
        menu.Items.Add("Rename Tab", null, (s, e) => RenameTab(page));
        menu.Items.Add("Close Tab", null, (s, e) => CloseTab(page));
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (name, hex) in TabColors.Palette)
        {
            var item = new ToolStripMenuItem(name)
            {
                ForeColor = HouseTheme.Text,
                BackColor = TabColors.Parse(hex),
            };
            string captured = hex;
            item.Click += (s, e) =>
            {
                SetPageColor(page, captured);
                _tabs.Invalidate();
                SyncDetailsColor();
            };
            menu.Items.Add(item);
        }
        menu.Show(_tabs, location);
    }

    private void SyncDetailsColor()
    {
        if (_tabs.SelectedTab != null)
            _details.SetTabColor(
                TabColors.Parse(_tabs.SelectedTab.Tag as string));
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.Shift && e.KeyCode == Keys.T)
        {
            AddTab(TabSessionState.TreeSize(TopDrive));
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.T)
        {
            // Ctrl+T: another four-pane tab. Ctrl+Shift+S: search.
            AddTab(TabSessionState.Quad(TopDrive));
            e.Handled = true;
        }
        else if (e.Control && e.Shift && e.KeyCode == Keys.S)
        {
            AddTab(TabSessionState.Search(TopDrive));
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F2 && _tabs.SelectedTab != null)
        {
            RenameTab(_tabs.SelectedTab);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.W && _tabs.SelectedTab != null)
        {
            CloseTab(_tabs.SelectedTab);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.F)
        {
            CurrentSearchTab()?.FocusSearch();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    private void SaveState()
    {
        try
        {
            var session = new SessionState
            {
                SelectedIndex = Math.Max(0, _tabs.SelectedIndex),
            };
            foreach (TabPage page in _tabs.TabPages)
            {
                TabSessionState? state = CapturePage(page);
                if (state != null) session.Tabs.Add(state);
            }
            Directory.CreateDirectory(AppPaths.AppDir);
            File.WriteAllText(StatePath, session.Serialize());
        }
        catch { /* state is convenience, never a crash */ }
    }

    // Build 1 kept state beside the exe; house standard keeps it
    // in %LOCALAPPDATA%. Copy once, never delete the old file.
    private static void MigrateLegacyState()
    {
        try
        {
            if (File.Exists(StatePath)) return;
            string legacy = Path.Combine(
                Path.GetDirectoryName(Environment.ProcessPath ?? ".")!,
                "state.json");
            if (File.Exists(legacy))
            {
                Directory.CreateDirectory(AppPaths.AppDir);
                File.Copy(legacy, StatePath);
            }
        }
        catch { }
    }

    private void RestoreTabs()
    {
        SessionState? session = null;
        try
        {
            if (File.Exists(StatePath))
                session = SessionState.Deserialize(
                    File.ReadAllText(StatePath));
        }
        catch { }
        // First run (or unreadable state): Penny default trio,
        // Quad + Search + TreeSize, quad selected.
        session ??= SessionState.Default(TopDrive);
        foreach (TabSessionState state in session.Tabs)
            AddTab(state, select: false);
        _tabs.SelectedIndex = Math.Clamp(session.SelectedIndex, 0,
            _tabs.TabPages.Count - 1);
        SyncDetailsColor();
    }
}

// Tab strip background in plum wash instead of native white.
public sealed class PlumTabControl : TabControl
{
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using var bg = new SolidBrush(HouseTheme.Wash);
        e.Graphics.FillRectangle(bg, ClientRectangle);
    }

    // Native tab strip paints white beside the tabs even with
    // owner-drawn tabs. Repaint every strip pixel not covered
    // by a tab rect in plum wash.
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (TabPages.Count == 0) return;
        int stripBottom = DisplayRectangle.Top;
        using var bg = new SolidBrush(HouseTheme.Wash);
        for (int y = 0; y < stripBottom; y += 2)
        {
            int x = 0;
            while (x < Width)
            {
                bool covered = false;
                int nextX = Width;
                for (int i = 0; i < TabPages.Count; i++)
                {
                    Rectangle r = GetTabRect(i);
                    if (y >= r.Top && y < r.Bottom)
                    {
                        if (x >= r.Left && x < r.Right)
                        {
                            covered = true;
                            nextX = r.Right;
                            break;
                        }
                        if (r.Left > x) nextX = Math.Min(nextX, r.Left);
                    }
                }
                if (!covered)
                    e.Graphics.FillRectangle(bg, x, y, nextX - x, 2);
                x = Math.Max(x + 1, nextX);
            }
        }
    }
}
