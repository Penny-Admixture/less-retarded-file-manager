using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// The notebook side pane, repurposed: file details and preview.
// Title bar wears the active tab color, exactly like the LRP note
// title. Preview is safe and fast: capped text read, capped image
// load, nothing executes.
public sealed class DetailsPane : Panel
{
    private readonly Label _title = new Label();
    private readonly TextBox _body = new TextBox();
    private readonly PictureBox _picture = new PictureBox();
    private readonly Button _openButton = HouseTheme.FlatButton("OPEN FOLDER");
    private readonly Button _copyButton = HouseTheme.FlatButton("COPY PATH");
    private Entry? _entry;

    public DetailsPane()
    {
        BackColor = HouseTheme.Wash;
        _title.Font = HouseTheme.HouseFont(17f);
        _title.TextAlign = ContentAlignment.MiddleLeft;
        _title.Padding = new Padding(12, 0, 8, 0);
        _title.AutoSize = false;
        _title.Text = "* DETAILS *";
        Controls.Add(_title);

        _body.Multiline = true;
        _body.ReadOnly = true;
        _body.ScrollBars = ScrollBars.Vertical;
        _body.BackColor = HouseTheme.Panel;
        _body.ForeColor = HouseTheme.Text;
        _body.BorderStyle = BorderStyle.None;
        _body.Font = HouseTheme.MonoFont(10.5f);
        HouseTheme.Untheme(_body);
        Controls.Add(_body);

        _picture.SizeMode = PictureBoxSizeMode.Zoom;
        _picture.BackColor = HouseTheme.Panel;
        _picture.Visible = false;
        Controls.Add(_picture);

        _openButton.Click += (s, e) =>
        {
            if (_entry == null) return;
            try
            {
                string target = _entry.IsDirectory
                    ? _entry.Path
                    : Path.GetDirectoryName(_entry.Path) ?? _entry.Path;
                Process.Start(new ProcessStartInfo("explorer.exe",
                    "\"" + target + "\"") { UseShellExecute = true });
            }
            catch { }
        };
        _copyButton.Click += (s, e) =>
        {
            if (_entry != null) Clipboard.SetText(_entry.Path);
        };
        Controls.Add(_openButton);
        Controls.Add(_copyButton);
        Resize += (s, e) => LayoutPane();
        LayoutPane();
    }

    public void SetTabColor(Color fill)
    {
        _title.BackColor = fill;
        _title.ForeColor = TabColors.TextOn(fill);
    }

    private void LayoutPane()
    {
        int pad = 10;
        int w = Math.Max(120, Width - pad * 2);
        _title.SetBounds(0, 0, Width, 38);
        int picH = _picture.Visible ? Math.Min(260, Height / 3) : 0;
        _picture.SetBounds(pad, 50, w, picH);
        _body.SetBounds(pad, 50 + picH + (picH > 0 ? 8 : 0), w,
            Math.Max(80, Height - 50 - picH - 72));
        _openButton.SetBounds(pad, Height - 54, w / 2 - 4, 42);
        _copyButton.SetBounds(pad + w / 2 + 4, Height - 54, w / 2 - 4, 42);
    }

    public void Show(Entry? entry, SearchIndex? index)
    {
        _entry = entry;
        _picture.Visible = false;
        _picture.Image?.Dispose();
        _picture.Image = null;
        if (entry == null)
        {
            _title.Text = "* DETAILS *";
            _body.Text = "* nothing selected yet *\r\n\r\n" +
                "Scan a drive, then click any file or folder. " +
                "Its size, path, dates, streams, and a safe " +
                "preview land here.\r\n\r\n" +
                "Double-click a folder to dive in. " +
                "Click a size-map tile to jump.";
            LayoutPane();
            return;
        }
        _title.Text = "  " + entry.Name;
        var sb = new StringBuilder();
        sb.AppendLine(entry.IsDirectory ? "FOLDER" : "FILE");
        sb.AppendLine("Path: " + entry.Path);
        sb.AppendLine("Size on disk: " + Format.Bytes(entry.TotalAllocated) +
                      " (" + entry.TotalAllocated.ToString("N0") + " bytes)");
        sb.AppendLine("Logical size: " + Format.Bytes(entry.TotalLogical) +
                      " (" + entry.TotalLogical.ToString("N0") + " bytes)");
        if (entry.IsDirectory)
            sb.AppendLine("Children: " + entry.Children.Count);
        sb.AppendLine("Modified: " + (entry.ModifiedUtc == default
            ? "unknown"
            : entry.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")));
        sb.AppendLine("MFT record: " + entry.Id);
        sb.AppendLine("Hard links: " + Math.Max(entry.LinkCount, entry.NameCount));
        if (entry.Sparse) sb.AppendLine("Sparse: yes, allocated is honest");
        if (entry.Compressed) sb.AppendLine("Compressed: yes");
        if (entry.Streams.Length > 0)
            sb.AppendLine("Alternate streams: " + entry.Streams);
        if (index != null)
        {
            sb.AppendLine();
            sb.AppendLine("Parent chain:");
            Entry? cur = entry;
            var seen = new System.Collections.Generic.HashSet<long>();
            while (cur != null && seen.Add(cur.Id))
            {
                sb.AppendLine("  " + cur.Path);
                if (cur.ParentId < 0) break;
                index.ById.TryGetValue(cur.ParentId, out cur);
            }
        }
        string preview = Preview(entry);
        if (preview.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- preview ---");
            sb.AppendLine(preview);
        }
        _body.Text = sb.ToString();
        _body.SelectionStart = 0;
        LayoutPane();
    }

    private string Preview(Entry entry)
    {
        if (entry.IsDirectory) return "";
        string ext = entry.Extension;
        try
        {
            if (ext is "png" or "jpg" or "jpeg" or "gif" or "bmp" or "webp")
            {
                if (entry.Logical > 64L << 20) return "(image too large to preview)";
                using var fs = new FileStream(entry.Path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite);
                _picture.Image = Image.FromStream(fs);
                _picture.Visible = true;
                return "";
            }
            if (ext is "txt" or "md" or "log" or "json" or "xml" or "csv" or
                "cs" or "py" or "js" or "ts" or "html" or "css" or "ini" or
                "cfg" or "sfs" or "bat" or "ps1" or "yml" or "yaml" or "toml")
            {
                using var fs = new FileStream(entry.Path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite);
                var buf = new byte[8192];
                int got = fs.Read(buf, 0, buf.Length);
                string text = Encoding.UTF8.GetString(buf, 0, got);
                return text + (entry.Logical > got ? "\n... (truncated)" : "");
            }
        }
        catch (Exception ex)
        {
            return "(preview failed: " + ex.Message + ")";
        }
        return "";
    }
}

// Monochrome plum tab shades (Penny 2026-12-23): no rainbow.
// Selected tab lighter plum, unselected muted toward wash.
public static class TabColors
{
    public static readonly (string Name, string Hex)[] Palette =
    {
        ("plum", "#6D4C9F"),
        ("mauve", "#7D5BA6"),
        ("dusty lilac", "#8E7CC3"),
        ("deep plum", "#5B3A8E"),
        ("soft violet", "#9A86C8"),
        ("grape", "#4E3575"),
        ("pale plum", "#A58FD0"),
    };

    public static Color Parse(string? hex)
    {
        if (!string.IsNullOrEmpty(hex) && hex.Length == 7 && hex[0] == '#' &&
            int.TryParse(hex.Substring(1),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out int rgb))
            return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255,
                rgb & 255);
        return Color.FromArgb(0x2E, 0x1F, 0x3F);
    }

    public static Color TextOn(Color fill)
    {
        double lum = 0.2126 * fill.R + 0.7152 * fill.G + 0.0722 * fill.B;
        return lum > 150 ? HouseTheme.AccentText : HouseTheme.Text;
    }

    public static Color Blend(Color a, Color b, double towardB) =>
        Color.FromArgb(
            (int)(a.R + (b.R - a.R) * towardB),
            (int)(a.G + (b.G - a.G) * towardB),
            (int)(a.B + (b.B - a.B) * towardB));

    // Old rainbow tab colors in saved state migrate to plum
    // shades; anything already plum stands.
    public static string Normalize(string? hex, int index)
    {
        foreach (var c in Palette)
            if (string.Equals(c.Hex, hex,
                StringComparison.OrdinalIgnoreCase))
                return c.Hex;
        return Palette[Math.Abs(index) % Palette.Length].Hex;
    }

    public static string PickUnused(
        System.Collections.Generic.IEnumerable<string> used)
    {
        var set = new System.Collections.Generic.HashSet<string>(
            used, StringComparer.OrdinalIgnoreCase);
        foreach (var c in Palette)
            if (!set.Contains(c.Hex)) return c.Hex;
        return Palette[0].Hex;
    }
}
