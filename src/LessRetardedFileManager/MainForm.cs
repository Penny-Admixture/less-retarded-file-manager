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
// side pane repurposed as file details. Orange rail from the
// goose-qt popup. Search is the superpower inside the file
// manager: every tab browses and searches the in-RAM MFT index.
public sealed class MainForm : Form
{
    public const string BuildLabel = "Build 3";
    public static string WindowTitle =>
        "Less Retarded File Manager v" + BinaryUpdate.CurrentVersion +
        " " + BuildLabel;

    private readonly Panel _rail = new Panel();
    private readonly TabControl _tabs = new TabControl();
    private readonly DetailsPane _details = new DetailsPane();
    private readonly Panel _splitter = new Panel();
    private readonly ComboBox _drive = new ComboBox();
    private readonly Button _scanButton = new Button();
    private readonly Button _newTabButton = new Button();
    private readonly Button _updateButton = new Button();
    private readonly Label _railStats = new Label();
    private readonly ToolTip _tip = new ToolTip();
    private double _detailsRatio = 0.24;
    private bool _draggingSplitter;

    private sealed class TabState
    {
        public string Drive { get; set; } = "C";
        public string Path { get; set; } = "";
        public string ColorHex { get; set; } = "#00B0FF";
    }

    private static string StatePath => AppPaths.StatePath;

    public MainForm()
    {
        Text = WindowTitle;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1520, 900);
        MinimumSize = new Size(1120, 640);
        AutoScaleMode = AutoScaleMode.None;
        HouseTheme.ApplyGhostShell(this);
        KeyPreview = true;
        KeyDown += MainForm_KeyDown;

        BuildRail();

        _tabs.Multiline = true;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.BackColor = HouseTheme.Wash;
        _tabs.ItemSize = new Size(170, 34);
        _tabs.Padding = new Point(14, 5);
        _tabs.ForeColor = Color.White;
        _tabs.Font = HouseTheme.HouseFont(16f);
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

        _splitter.BackColor = Color.FromArgb(90, 90, 90);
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
        _details.Show(null, null);
        LayoutShell();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        HouseTheme.DarkenTitleBar(this);
    }

    private void BuildRail()
    {
        _rail.BackColor = HouseTheme.Wash;
        _rail.Width = 196;

        var stripe = new Panel
        {
            BackColor = HouseTheme.RailOrange,
            Width = 6,
        };
        stripe.Name = "stripe";
        _rail.Controls.Add(stripe);
        var title = new Label
        {
            Text = "LESS RETARDED\nFILE MANAGER",
            ForeColor = HouseTheme.Text,
            Font = HouseTheme.HouseFont(20f),
            AutoSize = false,
            Height = 84,
        };
        _rail.Controls.Add(title);

        var driveLabel = new Label
        {
            Text = "DRIVE",
            ForeColor = HouseTheme.Muted,
            Font = HouseTheme.HouseFont(14f),
            AutoSize = true,
            Height = 22,
        };
        _rail.Controls.Add(driveLabel);

        HouseTheme.StyleCombo(_drive, 16f);
        _drive.Height = 32;
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady &&
                    d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    _drive.Items.Add(d.Name.Substring(0, 1));
            }
            catch { }
        }
        if (_drive.Items.Count == 0) _drive.Items.Add("C");
        _drive.SelectedIndex = 0;
        _rail.Controls.Add(_drive);

        _scanButton.Text = "SCAN";
        _scanButton.Height = 54;
        _scanButton.FlatStyle = FlatStyle.Flat;
        _scanButton.BackColor = HouseTheme.RailOrange;
        _scanButton.ForeColor = HouseTheme.RailBlue;
        _scanButton.Font = HouseTheme.HouseFont(24f);
        _scanButton.FlatAppearance.BorderColor = HouseTheme.RailBlue;
        _scanButton.FlatAppearance.BorderSize = 2;
        _scanButton.Cursor = Cursors.Hand;
        _scanButton.Click += async (s, e) =>
        {
            ExplorerTab? tab = CurrentTab();
            string drive = _drive.SelectedItem?.ToString() ?? "C";
            if (tab == null || tab.Drive != drive)
                tab = NewTab(drive, null);
            await tab.ScanAsync(t => _railStats.Text = t);
        };
        _rail.Controls.Add(_scanButton);

        _newTabButton.Text = "+ TAB";
        _newTabButton.Height = 40;
        _newTabButton.FlatStyle = FlatStyle.Flat;
        _newTabButton.BackColor = HouseTheme.Panel;
        _newTabButton.ForeColor = HouseTheme.Text;
        _newTabButton.Font = HouseTheme.HouseFont(17f);
        _newTabButton.FlatAppearance.BorderColor = HouseTheme.RailOrange;
        _newTabButton.FlatAppearance.BorderSize = 2;
        _newTabButton.Cursor = Cursors.Hand;
        _newTabButton.Click += (s, e) =>
            NewTab(_drive.SelectedItem?.ToString() ?? "C", null);
        _rail.Controls.Add(_newTabButton);

        _railStats.ForeColor = HouseTheme.Muted;
        _railStats.Font = HouseTheme.MonoFont(10f);
        _railStats.AutoSize = false;
        _railStats.Height = 180;
        _rail.Controls.Add(_railStats);

        bool devMode = SelfUpdate.ResolvedMode() == UpdateMode.Dev;
        _updateButton.Text = devMode ? "U dev UPDATE" : "U UPDATE";
        _updateButton.Height = 48;
        _updateButton.FlatStyle = FlatStyle.Flat;
        _updateButton.BackColor = HouseTheme.RailOrange;
        _updateButton.ForeColor = HouseTheme.RailBlue;
        _updateButton.Font = HouseTheme.HouseFont(19f);
        _updateButton.FlatAppearance.BorderColor = HouseTheme.Amber;
        _updateButton.FlatAppearance.BorderSize = 2;
        _updateButton.Cursor = Cursors.Hand;
        _tip.SetToolTip(_updateButton, devMode
            ? "Developer update: git pull, rebuild, restart. Tabs are kept."
            : "Update from GitHub Releases and restart. Tabs are kept. " +
              "No git, no compiler.");
        _updateButton.Click += (s, e) =>
        {
            SaveState();
            SelfUpdate.TryStart(this);
        };
        _rail.Controls.Add(_updateButton);
        Controls.Add(_rail);
    }

    private void LayoutShell()
    {
        int railW = 196;
        int detailsW = Math.Clamp(
            (int)(ClientSize.Width * _detailsRatio), 320, 440);
        int tabsW = ClientSize.Width - railW - detailsW - 6;
        _rail.SetBounds(0, 0, railW, ClientSize.Height);
        _tabs.SetBounds(railW, 0, Math.Max(200, tabsW), ClientSize.Height);
        _splitter.SetBounds(railW + tabsW, 0, 6, ClientSize.Height);
        _details.SetBounds(railW + tabsW + 6, 0, detailsW, ClientSize.Height);

        // Explicit rail layout: stripe, title, drive, SCAN,
        // + TAB, U UPDATE (prominent, top half), stats below.
        int x = 18, w = railW - 30, y = 12;
        foreach (Control c in _rail.Controls)
        {
            if (c == _updateButton) continue;
            if (c.Name == "stripe")
            {
                c.SetBounds(0, 0, 6, _rail.Height);
                continue;
            }
            c.SetBounds(x, y, w, c.Height);
            y += c.Height + 10;
            if (c == _newTabButton)
            {
                _updateButton.SetBounds(x, y, w, 48);
                y += 58;
            }
        }
    }

    private ExplorerTab? CurrentTab() =>
        _tabs.SelectedTab?.Controls.OfType<ExplorerTab>().FirstOrDefault();

    private ExplorerTab NewTab(string drive, string? path)
    {
        var tab = new ExplorerTab(drive)
        {
            Dock = DockStyle.Fill,
            ColorHex = TabColors.PickUnused(
                _tabs.TabPages.Cast<TabPage>()
                    .Select(p => p.Tag as string ?? "")),
        };
        var page = new TabPage(tab.TabTitle)
        {
            BackColor = HouseTheme.Wash,
            Tag = tab.ColorHex,
        };
        page.Controls.Add(tab);
        tab.TitleChanged += title => page.Text = title;
        tab.SelectionChanged += entry =>
        {
            if (_tabs.SelectedTab == page)
                _details.Show(entry, null);
        };
        tab.OpenInNewTab += (d, p) =>
        {
            ExplorerTab t = NewTab(d, p);
            _ = t.ScanAsync(s => _railStats.Text = s);
        };
        _tabs.TabPages.Add(page);
        _tabs.SelectedTab = page;
        SyncDetailsColor();
        if (path != null)
        {
            _ = tab.ScanAsync(s => _railStats.Text = s)
                .ContinueWith(_ => BeginInvoke(new Action(() =>
                    tab.NavigateToPath(path))));
        }
        return tab;
    }

    private void CloseTab(TabPage page)
    {
        _tabs.TabPages.Remove(page);
        page.Dispose();
        if (_tabs.TabPages.Count == 0)
            NewTab(_drive.SelectedItem?.ToString() ?? "C", null);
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
            ? Color.White : HouseTheme.GhostOutline))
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
                CurrentTab()?.FocusSearch();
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
            ForeColor = Color.White,
        };
        menu.Items.Add("New Tab", null, (s, e) =>
            NewTab(_drive.SelectedItem?.ToString() ?? "C", null));
        menu.Items.Add("Close Tab", null, (s, e) => CloseTab(page));
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (name, hex) in TabColors.Palette)
        {
            var item = new ToolStripMenuItem(name)
            {
                ForeColor = Color.White,
                BackColor = TabColors.Parse(hex),
            };
            string captured = hex;
            item.Click += (s, e) =>
            {
                page.Tag = captured;
                var tab = page.Controls.OfType<ExplorerTab>().FirstOrDefault();
                if (tab != null) tab.ColorHex = captured;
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
        if (e.Control && e.KeyCode == Keys.T)
        {
            NewTab(_drive.SelectedItem?.ToString() ?? "C", null);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.W && _tabs.SelectedTab != null)
        {
            CloseTab(_tabs.SelectedTab);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.F)
        {
            CurrentTab()?.FocusSearch();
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
            var states = new List<TabState>();
            foreach (TabPage page in _tabs.TabPages)
            {
                var tab = page.Controls.OfType<ExplorerTab>().FirstOrDefault();
                if (tab == null) continue;
                states.Add(new TabState
                {
                    Drive = tab.Drive,
                    Path = tab.CurrentPath,
                    ColorHex = tab.ColorHex,
                });
            }
            Directory.CreateDirectory(AppPaths.AppDir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(states));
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
        try
        {
            if (File.Exists(StatePath))
            {
                var states = JsonSerializer.Deserialize<List<TabState>>(
                    File.ReadAllText(StatePath));
                if (states != null && states.Count > 0)
                {
                    foreach (TabState s in states)
                    {
                        ExplorerTab tab = NewTab(s.Drive,
                            s.Path.Length > 3 ? s.Path : null);
                        tab.ColorHex = s.ColorHex;
                        if (_tabs.SelectedTab != null)
                            _tabs.SelectedTab.Tag = s.ColorHex;
                    }
                    _tabs.SelectedIndex = 0;
                    SyncDetailsColor();
                    return;
                }
            }
        }
        catch { }
        NewTab("C", null);
    }
}
