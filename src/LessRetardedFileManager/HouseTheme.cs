using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// House UI standards transplanted, not invented:
// - Less Retarded PowerShell MainForm.cs / TerminalControl.cs:
//   ghost shell, wash. Build 2 readability fix: opacity 0.97
//   over a solid wash, no TransparencyKey see-through soup
//   (0.88 over busy windows made every label unreadable).
//   RGB(10,14,20), default fore RGB(159,216,255), ghost outline
//   RGB(150,150,150), flat buttons wash/white/border-150, DWM
//   caption 0x0A0E14 with white text.
// - goose-qt popup.html: Big Shoulders Stencil Display bundled
//   font, bg #0d1117, panel #161b22, border #2b3346, text
//   #d8dee9, muted #8b95a7, orange rail #f0871f with deep blue
//   #0a2a66 text/border, accent blue #1f6feb.
// Protan-safe: meaning never carried by red/green alone; accents
// are orange/blue/cyan/amber with text labels.
public static class HouseTheme
{
    public static readonly Color Wash = Color.FromArgb(10, 14, 20);
    public static readonly Color Panel = Color.FromArgb(0x16, 0x1B, 0x22);
    public static readonly Color Border = Color.FromArgb(0x2B, 0x33, 0x46);
    public static readonly Color Text = Color.FromArgb(0xD8, 0xDE, 0xE9);
    public static readonly Color Muted = Color.FromArgb(0x8B, 0x95, 0xA7);
    public static readonly Color Fore = Color.FromArgb(159, 216, 255);
    public static readonly Color GhostOutline = Color.FromArgb(150, 150, 150);
    public static readonly Color RailOrange = Color.FromArgb(0xF0, 0x87, 0x1F);
    public static readonly Color RailBlue = Color.FromArgb(0x0A, 0x2A, 0x66);
    public static readonly Color AccentBlue = Color.FromArgb(0x1F, 0x6F, 0xEB);
    public static readonly Color Amber = Color.FromArgb(0xFF, 0xB0, 0x00);
    public static readonly Color Cyan = Color.FromArgb(0x00, 0xE5, 0xFF);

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

    // Ghost shell, readability-tuned: solid wash under a whisper
    // of transparency. Text must win over whatever is behind.
    public static void ApplyGhostShell(Form form)
    {
        form.TransparencyKey = Color.Empty;
        form.BackColor = Wash;
        form.Opacity = 1.0;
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
            int caption = 0x00140E0A; // RGB(10,14,20) as COLORREF
            DwmSetWindowAttribute(form.Handle, DwmwaCaptionColor, ref caption, 4);
            int text = 0x00FFFFFF;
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
            ForeColor = Color.White,
            Font = HouseFont(fontSize),
            TabStop = false,
            Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = GhostOutline;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 52, 68);
        return b;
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
    }
}
