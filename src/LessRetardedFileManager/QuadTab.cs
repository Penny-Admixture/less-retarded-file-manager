using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// Q-DIR four-pane tab (Penny 2026-12-26): four independent
// panes, each own path/history/selection, drag between panes
// copies. Multiple Quad tabs can exist side by side; each one
// keeps its own four panes across restarts.
public sealed class QuadTab : UserControl
{
    public string Drive { get; private set; } = "C";
    public string ColorHex { get; set; } = "#6D4C9F";
    public string CustomTitle { get; set; } = "";
    public event Action<Entry?>? SelectionChanged;
    public event Action<string>? TitleChanged;

    private readonly List<PaneControl> _panes = new List<PaneControl>();
    private PaneControl? _active;
    private readonly Panel _grid = new Panel();
    private readonly Panel _vSplit = new Panel();
    private readonly Panel _hSplit = new Panel();
    private double _colRatio = 0.5;
    private double _rowRatio = 0.5;
    private bool _dragV;
    private bool _dragH;

    public QuadTab(TabSessionState state)
    {
        Drive = IndexStore.NormalizeDrive(state.Drive);
        ColorHex = state.ColorHex;
        CustomTitle = state.Title == "QUAD" ? "" : state.Title;
        BackColor = HouseTheme.Wash;
        state.Normalize();
        for (int i = 0; i < 4; i++)
        {
            var pane = new PaneControl(Drive, state.Paths[i]);
            pane.Activated += p => SetActive(p);
            pane.SelectionChanged += entry =>
            {
                if (_active == pane) SelectionChanged?.Invoke(entry);
            };
            pane.PathChanged += p =>
            {
                if (_active == p) TitleChanged?.Invoke(TabTitle);
            };
            _panes.Add(pane);
            _grid.Controls.Add(pane);
        }
        Controls.Add(_grid);
        _vSplit.BackColor = HouseTheme.Border;
        _vSplit.Cursor = Cursors.VSplit;
        _vSplit.MouseDown += (s, e) => _dragV = true;
        _vSplit.MouseUp += (s, e) => _dragV = false;
        _vSplit.MouseMove += (s, e) =>
        {
            if (!_dragV || Width == 0) return;
            _colRatio = Math.Clamp(
                (double)PointToClient(Cursor.Position).X / Width, 0.2, 0.8);
            LayoutGrid();
        };
        _hSplit.BackColor = HouseTheme.Border;
        _hSplit.Cursor = Cursors.HSplit;
        _hSplit.MouseDown += (s, e) => _dragH = true;
        _hSplit.MouseUp += (s, e) => _dragH = false;
        _hSplit.MouseMove += (s, e) =>
        {
            if (!_dragH || Height == 0) return;
            _rowRatio = Math.Clamp(
                (double)PointToClient(Cursor.Position).Y / Height, 0.2, 0.8);
            LayoutGrid();
        };
        Controls.Add(_vSplit);
        Controls.Add(_hSplit);
        _vSplit.BringToFront();
        _hSplit.BringToFront();
        Resize += (s, e) => LayoutGrid();
        SetActive(_panes[0]);
        LayoutGrid();
    }

    public string TabTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CustomTitle)) return CustomTitle;
            string path = _active?.CurrentPath ?? Drive + ":\\";
            string leaf = path.TrimEnd('\\');
            int slash = leaf.LastIndexOf('\\');
            string name = slash >= 0 && slash < leaf.Length - 1
                ? leaf.Substring(slash + 1) : leaf;
            return "QUAD " + name;
        }
    }

    public IReadOnlyList<string> PanePaths =>
        _panes.Select(p => p.CurrentPath).ToList();

    public TabSessionState CaptureState()
    {
        TabSessionState state = TabSessionState.Quad(Drive, PanePaths);
        state.Title = TabTitle;
        state.ColorHex = ColorHex;
        return state;
    }

    private void SetActive(PaneControl pane)
    {
        _active = pane;
        foreach (PaneControl p in _panes) p.SetActive(p == pane);
        TitleChanged?.Invoke(TabTitle);
    }

    private void LayoutGrid()
    {
        _grid.SetBounds(0, 0, Width, Height);
        int gap = 6;
        int colW = Math.Max(80, (int)(Width * _colRatio) - gap / 2);
        int rowH = Math.Max(80, (int)(Height * _rowRatio) - gap / 2);
        int col2X = colW + gap;
        int row2Y = rowH + gap;
        int col2W = Math.Max(80, Width - col2X);
        int row2H = Math.Max(80, Height - row2Y);
        _panes[0].SetBounds(0, 0, colW, rowH);
        _panes[1].SetBounds(col2X, 0, col2W, rowH);
        _panes[2].SetBounds(0, row2Y, colW, row2H);
        _panes[3].SetBounds(col2X, row2Y, col2W, row2H);
        _vSplit.SetBounds(colW, 0, gap, Height);
        _hSplit.SetBounds(0, rowH, Width, gap);
    }
}
