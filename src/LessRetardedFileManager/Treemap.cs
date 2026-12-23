using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// Squarified treemap of the biggest children of a folder. Click a
// tile to drill into that folder. Colors are the house palette:
// orange, blue, cyan, amber, violet - protan-safe, labels carry
// the meaning, never color alone.
public sealed class TreemapControl : Control
{
    private static readonly Color[] Palette =
    {
        Color.FromArgb(0xF0, 0x87, 0x1F), // rail orange
        Color.FromArgb(0x1F, 0x6F, 0xEB), // accent blue
        Color.FromArgb(0x00, 0xB8, 0xD9), // cyan
        Color.FromArgb(0xFF, 0xB0, 0x00), // amber
        Color.FromArgb(0x7B, 0x2F, 0xFF), // violet
        Color.FromArgb(0x2E, 0xA0, 0x43), // green (labelled, never alone)
        Color.FromArgb(0xFF, 0x2E, 0x88), // magenta-rose
        Color.FromArgb(0x58, 0x65, 0xF2), // blurple
    };

    private sealed class Tile
    {
        public Entry Entry = null!;
        public RectangleF Rect;
        public Color Color;
    }

    private readonly List<Tile> _tiles = new List<Tile>();
    private Entry? _root;

    public event Action<Entry>? TileClicked;

    public TreemapControl()
    {
        BackColor = HouseTheme.Wash;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    public void Show(Entry? root)
    {
        _root = root;
        LayoutTiles();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutTiles();
    }

    private void LayoutTiles()
    {
        _tiles.Clear();
        if (_root == null || Width < 40 || Height < 40) return;
        var items = _root.Children
            .Where(c => c.TotalAllocated > 0)
            .OrderByDescending(c => c.TotalAllocated)
            .Take(60).ToList();
        if (items.Count == 0) return;
        long total = items.Sum(c => c.TotalAllocated);
        if (total <= 0) return;
        Squarify(items, total, new RectangleF(0, 0, Width, Height), 0);
    }

    private void Squarify(List<Entry> items, long total, RectangleF rect, int colorSeed)
    {
        if (items.Count == 0 || rect.Width <= 1 || rect.Height <= 1) return;
        if (items.Count == 1)
        {
            _tiles.Add(new Tile
            {
                Entry = items[0],
                Rect = rect,
                Color = Palette[colorSeed % Palette.Length],
            });
            return;
        }
        // Split along the longer side at the point nearest half the area.
        long half = total / 2;
        long acc = 0;
        int split = 1;
        for (int i = 0; i < items.Count - 1; i++)
        {
            acc += items[i].TotalAllocated;
            split = i + 1;
            if (acc >= half) break;
        }
        var first = items.Take(split).ToList();
        var rest = items.Skip(split).ToList();
        long firstTotal = first.Sum(c => c.TotalAllocated);
        float frac = (float)firstTotal / total;
        if (rect.Width >= rect.Height)
        {
            float w = rect.Width * frac;
            Squarify(first, firstTotal,
                new RectangleF(rect.X, rect.Y, w, rect.Height), colorSeed);
            Squarify(rest, total - firstTotal,
                new RectangleF(rect.X + w, rect.Y, rect.Width - w, rect.Height),
                colorSeed + split);
        }
        else
        {
            float h = rect.Height * frac;
            Squarify(first, firstTotal,
                new RectangleF(rect.X, rect.Y, rect.Width, h), colorSeed);
            Squarify(rest, total - firstTotal,
                new RectangleF(rect.X, rect.Y + h, rect.Width, rect.Height - h),
                colorSeed + split);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(HouseTheme.Wash);
        using var borderPen = new Pen(HouseTheme.Wash, 2f);
        foreach (Tile t in _tiles)
        {
            using var brush = new SolidBrush(Color.FromArgb(215, t.Color));
            g.FillRectangle(brush, t.Rect);
            g.DrawRectangle(borderPen, t.Rect.X, t.Rect.Y, t.Rect.Width, t.Rect.Height);
            if (t.Rect.Width > 70 && t.Rect.Height > 30)
            {
                string label = t.Entry.Name + "\n" + Format.Bytes(t.Entry.TotalAllocated);
                using Font font = HouseTheme.HouseFont(13f);
                using var textBrush = new SolidBrush(Color.White);
                var textRect = new RectangleF(
                    t.Rect.X + 5, t.Rect.Y + 4, t.Rect.Width - 10, t.Rect.Height - 8);
                g.DrawString(label, font, textBrush, textRect);
            }
        }
        if (_tiles.Count == 0)
        {
            using Font font = HouseTheme.HouseFont(17f);
            using var brush = new SolidBrush(HouseTheme.Muted);
            g.DrawString("SCAN A DRIVE. THE MAP APPEARS HERE.", font, brush, 16, 16);
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        foreach (Tile t in _tiles)
        {
            if (t.Rect.Contains(e.Location))
            {
                TileClicked?.Invoke(t.Entry);
                return;
            }
        }
    }
}
