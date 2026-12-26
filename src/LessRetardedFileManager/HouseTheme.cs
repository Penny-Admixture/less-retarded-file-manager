using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// House style, Penny order 2026-12-23 16:37 EST: monochrome
// dark kawaii transparent plum, after penny-marie-notes and
// Immutable Clipboard, slightly less transparent than
// Clipboard's 70% wash, more like Less Retarded PowerShell.
// No bright colors, no orange, no tab rainbow. Deep plum
// wash, pale lavender-grey text (never deep purple text on
// black, protan rule), muted plum borders, one soft plum
// accent. Kawaii touches stay tasteful: soft rounded
// buttons, sparse sparkle glyphs, cute empty states.
public static class HouseTheme
{
    public static Color Wash { get; private set; } = Color.FromArgb(0x17, 0x10, 0x1F);
    public static Color Panel { get; private set; } = Color.FromArgb(0x24, 0x18, 0x31);
    public static Color PanelAlt { get; private set; } = Color.FromArgb(0x2E, 0x1F, 0x3F);
    public static Color Border { get; private set; } = Color.FromArgb(0x4A, 0x35, 0x60);
    public static Color Text { get; private set; } = Color.FromArgb(0xE8, 0xDF, 0xF2);
    public static Color Muted { get; private set; } = Color.FromArgb(0xB3, 0xA3, 0xC7);
    public static Color Fore { get; private set; } = Color.FromArgb(0xD9, 0xC7, 0xF2);
    public static Color GhostOutline { get; private set; } = Color.FromArgb(0x6B, 0x55, 0x85);
    public static Color Accent { get; private set; } = Color.FromArgb(0x8E, 0x6F, 0xB8);
    public static Color AccentSoft { get; private set; } = Color.FromArgb(0xA5, 0x8F, 0xC9);
    public static Color AccentText { get; private set; } = Color.FromArgb(0x1D, 0x12, 0x29);
    // Legacy names kept so call sites compile; all plum now.
    public static Color AccentBlue => Accent;
    public static Color Amber => AccentSoft;
    public static Color Cyan => AccentSoft;

    public static ThemeSettings Current { get; private set; } =
        ThemeSettings.HousePlum();

    private static Color ParseHex(string hex) => TabColors.Parse(hex);

    private static Color BlendToward(Color a, Color b, double t) =>
        Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));

    // Color as a first-class citizen: foreground, background,
    // panel, and accent are Penny's picks; the rest of the
    // palette derives from them so the whole shell follows.
    public static void Apply(ThemeSettings settings)
    {
        settings.Normalize();
        Current = settings;
        Text = ParseHex(settings.ForegroundHex);
        Fore = BlendToward(Text, ParseHex(settings.AccentHex), 0.25);
        Muted = BlendToward(Text, ParseHex(settings.BackgroundHex), 0.35);
        Wash = ParseHex(settings.BackgroundHex);
        Panel = ParseHex(settings.PanelHex);
        PanelAlt = BlendToward(Panel, ParseHex(settings.AccentHex), 0.22);
        Accent = ParseHex(settings.AccentHex);
        AccentSoft = BlendToward(Accent, Text, 0.35);
        Border = BlendToward(Panel, Accent, 0.45);
        GhostOutline = BlendToward(Panel, Accent, 0.65);
        AccentText = ThemeSettings.Luminance(settings.AccentHex) > 0.35
            ? Color.FromArgb(0x1D, 0x12, 0x29) : Text;
    }

    private static PrivateFontCollection? _fonts;

    public static Font HouseFont(float size, bool light = false)
    {
        try
        {
            if (_fonts == null)
            {
                _fonts = new PrivateFontCollection();
                string dir = Path.Combine(AppContext.BaseDirectory, "fonts");
                foreach (string file in new[]
                {
                    "BigShouldersStencilDisplay-Light.ttf",
                    "BigShouldersStencilDisplay-Regular.ttf",
                })
                {
                    string path = Path.Combine(dir, file);
                    if (File.Exists(path)) _fonts.AddFontFile(path);
                }
            }
            foreach (FontFamily family in _fonts.Families)
            {
                if (family.Name.Contains("Big Shoulders"))
                    return new Font(family, size, FontStyle.Regular,
                        GraphicsUnit.Pixel);
            }
        }
        catch { /* fall through to condensed fallback */ }
        try { return new Font("Arial Narrow", size, FontStyle.Bold, GraphicsUnit.Pixel); }
        catch { return new Font(FontFamily.GenericSansSerif, size, FontStyle.Bold, GraphicsUnit.Pixel); }
    }

    // Build 3: ALL house font sizes are PIXELS, never points.
    // Point sizes + AutoScaleMode.Dpi double-scaled on Penny's
    // display: 17pt became ~45px and every label burst its box.
    // Pixel units render the same at any DPI setting.
    public static Font MonoFont(float size) =>
        new Font("Consolas", size * 1.35f, FontStyle.Regular,
            GraphicsUnit.Pixel);

    // Dark glass plum: 0.88 opacity, slightly less transparent
    // than Immutable Clipboard's 70% wash, LRP-ghost territory.
    // Text stays readable over busy windows; no soup.
    public static void ApplyGhostShell(Form form)
    {
        form.TransparencyKey = Color.Empty;
        form.BackColor = Wash;
        form.Opacity = Current.Opacity;
    }

    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hWnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    public static void DarkenTitleBar(Form form)
    {
        try
        {
            int caption = 0x001F1017; // plum wash as COLORREF
            DwmSetWindowAttribute(form.Handle, DwmwaCaptionColor, ref caption, 4);
            int text = 0x00F2DFE8; // pale lavender
            DwmSetWindowAttribute(form.Handle, DwmwaTextColor, ref text, 4);
        }
        catch { /* older Windows: default caption, app still works */ }
    }

    public static Button FlatButton(string text, float fontSize = 15f)
    {
        var b = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Panel,
            ForeColor = Text,
            Font = HouseFont(fontSize),
            TabStop = false,
            Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = Border;
        b.FlatAppearance.MouseOverBackColor = PanelAlt;
        RoundButton(b);
        return b;
    }

    // Kawaii soft corners where WinForms allows: rounded
    // region on flat buttons, reapplied on resize.
    public static void RoundButton(Button b)
    {
        void Apply()
        {
            if (b.Width < 8 || b.Height < 8) return;
            int r = Math.Min(14, b.Height / 2);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(0, 0, r, r, 180, 90);
            path.AddArc(b.Width - r - 1, 0, r, r, 270, 90);
            path.AddArc(b.Width - r - 1, b.Height - r - 1, r, r, 0, 90);
            path.AddArc(0, b.Height - r - 1, r, r, 90, 90);
            path.CloseFigure();
            b.Region = new Region(path);
        }
        b.Resize += (s, e) => Apply();
        Apply();
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(
        IntPtr hWnd, string? subAppName, string? subIdList);

    // Native themed faces (tab strip, combo button, checkbox,
    // scrollbar) paint white over the plum shell. Opting the
    // control out of visual styles lets BackColor win.
    public static void Untheme(Control c)
    {
        void Apply()
        {
            try { SetWindowTheme(c.Handle, "", ""); } catch { }
            c.Invalidate();
        }
        if (c.IsHandleCreated) Apply();
        c.HandleCreated += (s, e) => Apply();
    }

    public static void StyleTextBox(TextBox box, float fontSize = 16f)
    {
        box.BackColor = Panel;
        box.ForeColor = Text;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Font = HouseFont(fontSize);
    }

    public static void StyleCombo(ComboBox combo, float fontSize = 15f)
    {
        combo.BackColor = Panel;
        combo.ForeColor = Text;
        combo.FlatStyle = FlatStyle.Flat;
        combo.Font = HouseFont(fontSize);
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        // Owner-drawn so no white native combo face survives
        // the plum shell.
        Untheme(combo);
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.ItemHeight = 24;
        combo.DrawItem += (s, e) =>
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using var bg = new SolidBrush(selected ? PanelAlt : Panel);
            e.Graphics.FillRectangle(bg, e.Bounds);
            string text = e.Index >= 0
                ? combo.Items[e.Index]?.ToString() ?? "" : combo.Text;
            TextRenderer.DrawText(e.Graphics, text, combo.Font,
                Rectangle.Inflate(e.Bounds, -6, 0), Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        };
    }
}


// Text mapped to a picture, Penny Marie Notes style: glyphs
// are filled with the image itself via a texture brush, so
// the picture shows through the letterforms. Falls back to
// flat foreground color when no picture is picked or the file
// is missing.
public sealed class PictureLabel : Label
{
    private Image? _picture;
    private string _picturePath = "";

    public void SetPicture(string? path)
    {
        if (string.Equals(path, _picturePath,
                StringComparison.OrdinalIgnoreCase)) return;
        _picturePath = path ?? "";
        _picture?.Dispose();
        _picture = null;
        try
        {
            if (_picturePath.Length > 0 && File.Exists(_picturePath))
            {
                // Copy via stream so the file is never locked.
                using var stream = new FileStream(_picturePath,
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using Image loaded = Image.FromStream(stream);
                _picture = new Bitmap(loaded);
            }
        }
        catch { _picture = null; }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_picture == null)
        {
            base.OnPaint(e);
            return;
        }
        e.Graphics.SmoothingMode =
            System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new TextureBrush(
            _picture, System.Drawing.Drawing2D.WrapMode.Tile);
        var format = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Near,
        };
        e.Graphics.DrawString(Text, Font, brush,
            new RectangleF(0, 0, Width, Height), format);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _picture?.Dispose();
        base.Dispose(disposing);
    }
}
