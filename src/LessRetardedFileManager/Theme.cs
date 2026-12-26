using System;
using System.Text.Json;

namespace LessRetardedFileManager;

// Appearance (Penny 2026-12-26): immutable-clipboard / Penny
// Marie Notes house style. Transparency is a first-class
// setting, color is a first-class citizen, and both text and
// background can be mapped to a picture, because depending on
// the picture picked for each it looked really trippy.
// House plum stays the default. Pure settings + contrast math,
// no WinForms, so tests cover persistence headless.
public enum PictureFit { Stretch, Tile, Center }

public sealed class ThemeSettings
{
    public double Opacity { get; set; } = 0.88;
    public string ForegroundHex { get; set; } = "#E8DFF2";
    public string BackgroundHex { get; set; } = "#17101F";
    public string PanelHex { get; set; } = "#241831";
    public string AccentHex { get; set; } = "#8E6FB8";
    public string TextPicturePath { get; set; } = "";
    public string BackgroundPicturePath { get; set; } = "";
    public PictureFit BackgroundFit { get; set; } = PictureFit.Stretch;
    // Build 8: goose-qt Tab Colours theme name when the colors
    // came from the gallery; "" = house plum or hand-picked.
    public string ThemeName { get; set; } = "";

    public static ThemeSettings HousePlum() => new ThemeSettings();

    // Named transparency presets from the house apps.
    public static readonly (string Name, double Opacity)[] OpacityPresets =
    {
        ("Clipboard ghost 70%", 0.70),
        ("House plum 88%", 0.88),
        ("Solid 100%", 1.00),
    };

    public void Normalize()
    {
        Opacity = Math.Clamp(Opacity, 0.35, 1.0);
        ForegroundHex = NormalizeHex(ForegroundHex, "#E8DFF2");
        BackgroundHex = NormalizeHex(BackgroundHex, "#17101F");
        PanelHex = NormalizeHex(PanelHex, "#241831");
        AccentHex = NormalizeHex(AccentHex, "#8E6FB8");
        TextPicturePath ??= "";
        BackgroundPicturePath ??= "";
        ThemeName = (ThemeName ?? "").Trim();
    }

    public static string NormalizeHex(string? hex, string fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string h = hex.Trim();
        if (!h.StartsWith("#")) h = "#" + h;
        if (h.Length != 7) return fallback;
        foreach (char c in h.Substring(1))
            if (!Uri.IsHexDigit(c)) return fallback;
        return h.ToUpperInvariant();
    }

    public string Serialize()
    {
        Normalize();
        return JsonSerializer.Serialize(this);
    }

    public static ThemeSettings? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            ThemeSettings? settings =
                JsonSerializer.Deserialize<ThemeSettings>(json);
            if (settings == null) return null;
            settings.Normalize();
            return settings;
        }
        catch { return null; }
    }

    // WCAG relative luminance + contrast ratio. Used to warn,
    // never to block Penny's pick: protan rule is no dark red
    // or deep purple text on black, and meaning never carried
    // by red/green or blue/purple alone.
    public static double Luminance(string hex)
    {
        string h = NormalizeHex(hex, "#000000");
        double Channel(int i)
        {
            double v = Convert.ToInt32(h.Substring(i, 2), 16) / 255.0;
            return v <= 0.03928 ? v / 12.92
                : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) +
               0.0722 * Channel(5);
    }

    public static double ContrastRatio(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
        return (hi + 0.05) / (lo + 0.05);
    }

    public string? ContrastWarning()
    {
        double ratio = ContrastRatio(ForegroundHex, BackgroundHex);
        if (ratio >= 4.5) return null;
        return "Low contrast " + ratio.ToString("0.0") +
               ":1. Dark red or deep purple text on a dark " +
               "background will be hard to read with protan vision. " +
               "Your pick still applies if you want it.";
    }
}
