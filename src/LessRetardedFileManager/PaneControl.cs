using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// One pane of a Quad tab (Q-DIR style). Own path, history, and
// selection. With a scanned index it lists from RAM with folder
// size rollups; before any scan it lists the real directory so
// the quad is useful the second the app opens. Dragging files
// to another pane copies them; nothing here moves or deletes.
public sealed class PaneControl : UserControl
{
    public string Drive { get; private set; } = "C";
    public string CurrentPath { get; private set; } = "C:\\";
    public bool IsActive { get; private set; }
    public event Action<PaneControl>? Activated;
    public event Action<Entry?>? SelectionChanged;
    public event Action<PaneControl>? PathChanged;

    private readonly Button _desktop =
        HouseTheme.FlatButton("DESKTOP", 11f);
    private readonly Button _projects =
        HouseTheme.FlatButton("PROJECTS", 11f);
    private readonly Button _back = HouseTheme.FlatButton("<", 14f);
    private readonly Button _up = HouseTheme.FlatButton("UP", 13f);
    private readonly TextBox _pathBox = new TextBox();
    private readonly ListView _list = new ListView();
    private readonly Label _status = new Label();
    private readonly Stack<string> _backStack = new Stack<string>();
    private readonly List<Row> _rows = new List<Row>();

    private sealed class Row
    {
        public string Name = "";
        public string Path = "";
        public bool IsDirectory;
        public long Allocated;
        public DateTime ModifiedUtc;
        public Entry? Entry;
    }

    public PaneControl(string drive, string path)
    {
        Drive = IndexStore.NormalizeDrive(drive);
        BackColor = HouseTheme.Wash;
        BorderStyle = BorderStyle.FixedSingle;
        Build();
        IndexStore.IndexReady += OnIndexReady;
        Disposed += (s, e) => IndexStore.IndexReady -= OnIndexReady;
        Navigate(string.IsNullOrWhiteSpace(path) ? Drive + ":\\" : path,
            push: false);
    }

    private void OnIndexReady(string drive)
    {
        if (!string.Equals(drive, Drive, StringComparison.OrdinalIgnoreCase))
            return;
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(new Action(RefreshList));
        else RefreshList();
    }

    public void SetActive(bool active)
    {
        IsActive = active;
        BorderStyle = active ? BorderStyle.FixedSingle : BorderStyle.None;
        _pathBox.BackColor = active ? HouseTheme.PanelAlt : HouseTheme.Panel;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!IsActive) return;
        using var pen = new Pen(HouseTheme.AccentSoft, 2f);
        e.Graphics.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
    }

    private void Build()
    {
        // Jump buttons (experiment): history-preserving, so
        // back returns to where the pane was.
        _desktop.Click += (s, e) => Navigate(
            JumpTargets.DesktopPath(Environment.GetFolderPath(
                Environment.SpecialFolder.Desktop)), push: true);
        _projects.Click += (s, e) => Navigate(
            JumpTargets.ProjectsPath, push: true);
        Controls.Add(_desktop);
        Controls.Add(_projects);
        _back.Click += (s, e) =>
        {
            if (_backStack.Count > 0) Navigate(_backStack.Pop(), push: false);
        };
        _up.Click += (s, e) =>
        {
            string? parent = ParentOf(CurrentPath);
            if (parent != null) Navigate(parent, push: true);
        };
        Controls.Add(_back);
        Controls.Add(_up);

        HouseTheme.StyleTextBox(_pathBox, 15f);
        _pathBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Navigate(_pathBox.Text.Trim(), push: true);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        };
        _pathBox.Enter += (s, e) => Activated?.Invoke(this);
        Controls.Add(_pathBox);

        _list.View = View.Details;
        _list.VirtualMode = true;
        _list.FullRowSelect = true;
        _list.AllowDrop = true;
        _list.BackColor = HouseTheme.Panel;
        _list.ForeColor = HouseTheme.Text;
        _list.BorderStyle = BorderStyle.None;
        _list.Font = HouseTheme.MonoFont(10f);
        HouseTheme.Untheme(_list);
        _list.Columns.Add("Name", 260);
        _list.Columns.Add("Size", 110);
        _list.Columns.Add("Modified", 130);
        _list.RetrieveVirtualItem += (s, e) =>
        {
            Row row = _rows[e.ItemIndex];
            var item = new ListViewItem(
                (row.IsDirectory ? "[DIR] " : "") + row.Name);
            item.SubItems.Add(row.Allocated > 0
                ? Format.Bytes(row.Allocated) : "");
            item.SubItems.Add(row.ModifiedUtc == default
                ? "" : row.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            e.Item = item;
        };
        _list.SelectedIndexChanged += (s, e) =>
            SelectionChanged?.Invoke(SelectedRow()?.Entry);
        _list.DoubleClick += (s, e) =>
        {
            Row? row = SelectedRow();
            if (row == null) return;
            if (row.IsDirectory) Navigate(row.Path, push: true);
            else OpenFile(row.Path);
        };
        _list.MouseDown += (s, e) =>
        {
            Activated?.Invoke(this);
            if (e.Button != MouseButtons.Left) return;
            ListViewItem? item = _list.GetItemAt(e.X, e.Y);
            if (item == null || item.Index >= _rows.Count) return;
            string[] paths = SelectedPaths();
            if (paths.Length == 0) paths = new[] { _rows[item.Index].Path };
            // Drag copies. Q-DIR muscle memory, house read-only law:
            // the source is never moved or deleted by a drag.
            _list.DoDragDrop(new DataObject(DataFormats.FileDrop, paths),
                DragDropEffects.Copy);
        };
        _list.DragEnter += (s, e) =>
        {
            e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
        };
        _list.DragDrop += (s, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
                CopyInto(files);
        };
        var menu = new ContextMenuStrip
        {
            BackColor = HouseTheme.Wash,
            ForeColor = HouseTheme.Text,
        };
        menu.Items.Add("Open", null, (s, e) =>
        {
            Row? row = SelectedRow();
            if (row == null) return;
            if (row.IsDirectory) Navigate(row.Path, push: true);
            else OpenFile(row.Path);
        });
        menu.Items.Add("Copy path", null, (s, e) =>
        {
            Row? row = SelectedRow();
            if (row != null) Clipboard.SetText(row.Path);
        });
        menu.Items.Add("Refresh", null, (s, e) => RefreshList());
        _list.ContextMenuStrip = menu;
        Controls.Add(_list);

        _status.ForeColor = HouseTheme.Muted;
        _status.Font = HouseTheme.MonoFont(9.5f);
        _status.AutoSize = false;
        Controls.Add(_status);
        Resize += (s, e) => LayoutPane();
        LayoutPane();
    }

    private void LayoutPane()
    {
        int pad = 6;
        int w = Math.Max(120, Width - pad * 2);
        // DESKTOP/PROJECTS only on C panes; path box shortens
        // to make room, full width again on non-C panes.
        bool jumps = JumpTargets.ShowForPath(CurrentPath);
        _desktop.Visible = jumps;
        _projects.Visible = jumps;
        int x = pad;
        if (jumps)
        {
            _desktop.SetBounds(x, pad, 78, 28); x += 82;
            _projects.SetBounds(x, pad, 88, 28); x += 92;
        }
        _back.SetBounds(x, pad, 34, 28); x += 38;
        _up.SetBounds(x, pad, 46, 28); x += 50;
        _pathBox.SetBounds(x, pad,
            Math.Max(60, pad + w - x), 28);
        _list.SetBounds(pad, pad + 34, w, Math.Max(60, Height - pad * 2 - 58));
        _status.SetBounds(pad, Height - pad - 20, w, 20);
        if (_list.Columns.Count >= 3)
        {
            int inner = Math.Max(200, w - 2);
            _list.Columns[0].Width = inner * 52 / 100;
            _list.Columns[1].Width = inner * 20 / 100;
            _list.Columns[2].Width = inner -
                _list.Columns[0].Width - _list.Columns[1].Width;
        }
    }

    public void Navigate(string path, bool push)
    {
        if (string.IsNullOrWhiteSpace(path)) path = Drive + ":\\";
        path = path.Trim();
        if (path.Length == 2 && path[1] == ':') path += "\\";
        if (push && !string.Equals(path, CurrentPath,
                StringComparison.OrdinalIgnoreCase))
            _backStack.Push(CurrentPath);
        CurrentPath = path;
        string drive = path.Length >= 2 && path[1] == ':'
            ? path.Substring(0, 1) : Drive;
        Drive = IndexStore.NormalizeDrive(drive);
        _pathBox.Text = CurrentPath;
        LayoutPane();
        RefreshList();
        PathChanged?.Invoke(this);
    }

    public void RefreshList()
    {
        _rows.Clear();
        string source;
        if (IndexStore.TryGet(Drive, out SearchIndex? index, out _) &&
            index != null)
        {
            Entry? folder = index.Entries.FirstOrDefault(e =>
                e.IsDirectory && string.Equals(e.Path, CurrentPath,
                    StringComparison.OrdinalIgnoreCase));
            if (folder != null)
            {
                foreach (Entry child in folder.Children
                             .OrderByDescending(c => c.IsDirectory)
                             .ThenBy(c => c.Name,
                                 StringComparer.OrdinalIgnoreCase))
                {
                    _rows.Add(new Row
                    {
                        Name = child.Name,
                        Path = child.Path,
                        IsDirectory = child.IsDirectory,
                        Allocated = child.TotalAllocated,
                        ModifiedUtc = child.ModifiedUtc,
                        Entry = child,
                    });
                }
                source = "MFT index, sizes rolled up";
            }
            else source = "not in index: " + CurrentPath;
        }
        else
        {
            source = "live folder (SCAN for instant sizes)";
            try
            {
                var dir = new DirectoryInfo(CurrentPath);
                foreach (DirectoryInfo d in dir.GetDirectories()
                             .OrderBy(d => d.Name,
                                 StringComparer.OrdinalIgnoreCase))
                    _rows.Add(new Row
                    {
                        Name = d.Name,
                        Path = d.FullName,
                        IsDirectory = true,
                        ModifiedUtc = d.LastWriteTimeUtc,
                    });
                foreach (FileInfo f in dir.GetFiles()
                             .OrderBy(f => f.Name,
                                 StringComparer.OrdinalIgnoreCase))
                    _rows.Add(new Row
                    {
                        Name = f.Name,
                        Path = f.FullName,
                        IsDirectory = false,
                        Allocated = f.Length,
                        ModifiedUtc = f.LastWriteTimeUtc,
                    });
            }
            catch (Exception ex)
            {
                source = ex.Message;
            }
        }
        _list.VirtualListSize = _rows.Count;
        _list.Invalidate();
        _status.Text = _rows.Count + " items - " + source;
    }

    private Row? SelectedRow()
    {
        if (_list.SelectedIndices.Count == 0) return null;
        int i = _list.SelectedIndices[0];
        return i >= 0 && i < _rows.Count ? _rows[i] : null;
    }

    private string[] SelectedPaths() =>
        _list.SelectedIndices.Cast<int>()
            .Where(i => i >= 0 && i < _rows.Count)
            .Select(i => _rows[i].Path).ToArray();

    private void CopyInto(string[] files)
    {
        int copied = 0;
        foreach (string file in files)
        {
            try
            {
                string dest = Path.Combine(CurrentPath, Path.GetFileName(file));
                if (string.Equals(dest, file,
                        StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(file))
                {
                    CopyDirectory(file, dest);
                    copied++;
                }
                else if (File.Exists(file) && !File.Exists(dest))
                {
                    File.Copy(file, dest);
                    copied++;
                }
            }
            catch (Exception ex)
            {
                _status.Text = "copy failed: " + ex.Message;
            }
        }
        if (copied > 0)
        {
            RefreshList();
            _status.Text = "copied " + copied + " item(s) into " + CurrentPath;
        }
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (string file in Directory.GetFiles(source))
        {
            string target = Path.Combine(dest, Path.GetFileName(file));
            if (!File.Exists(target)) File.Copy(file, target);
        }
        foreach (string sub in Directory.GetDirectories(source))
            CopyDirectory(sub, Path.Combine(dest, Path.GetFileName(sub)));
    }

    private static string? ParentOf(string path)
    {
        string trimmed = path.TrimEnd('\\');
        if (trimmed.Length <= 2) return null;
        int slash = trimmed.LastIndexOf('\\');
        if (slash < 0) return null;
        string parent = trimmed.Substring(0, slash);
        return parent.Length == 2 ? parent + "\\" : parent;
    }

    private static void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path)
                { UseShellExecute = true });
        }
        catch { }
    }
}
