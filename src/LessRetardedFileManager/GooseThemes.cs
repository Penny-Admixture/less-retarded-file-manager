using System;
using System.Collections.Generic;

namespace LessRetardedFileManager;

// Build 8 (Penny 2026-12-26 03:14 EST): goose-qt Tab Colours
// gallery ported as whole-app themes. Exact source values,
// not reconstructed: goose_qt/ui/tab_colors.py GALLERY
// (name, family, background, text, accent), 75 schemes
// across 10 families. Derived slots follow goose scheme():
// panel = mix(bg, text, 0.07) (BG_RAISED), selected =
// mix(bg, accent, 0.38) (SEL). Pure data + math, no WinForms,
// so tests cover apply/persist/contrast headless.
public sealed record GooseTheme(string Name, string Family,
    string BackgroundHex, string TextHex, string AccentHex)
{
    public string PanelHex => GooseThemes.Mix(BackgroundHex, TextHex, 0.07);
    public string SelectedHex => GooseThemes.Mix(BackgroundHex, AccentHex, 0.38);
    public double Contrast =>
        ThemeSettings.ContrastRatio(TextHex, BackgroundHex);

    // Whole-app apply: colors + name only. Transparency and
    // picture mapping are Penny's separate layers and survive
    // a theme switch untouched.
    public void ApplyTo(ThemeSettings settings)
    {
        settings.BackgroundHex = BackgroundHex;
        settings.ForegroundHex = TextHex;
        settings.PanelHex = PanelHex;
        settings.AccentHex = AccentHex;
        settings.ThemeName = Name;
        settings.Normalize();
    }
}

public static class GooseThemes
{
    public static readonly string[] Families =
    {
        "light", "dark", "low contrast", "high contrast", "retro",
        "neon", "earth", "pastel", "monochrome", "print",
    };

    public static readonly GooseTheme[] Gallery =
    {
        new("Tan & Tangerine", "light", "#E8D9BF", "#9C3D06", "#2F6F73"),
        new("Paper & Ink", "light", "#F6F1E3", "#1D2A4A", "#C0392B"),
        new("Cream & Forest", "light", "#F3ECD6", "#1F4D2B", "#B5651D"),
        new("Mint & Plum", "light", "#DFF3E8", "#4A1D4F", "#D1495B"),
        new("Blush & Burgundy", "light", "#F7DFE0", "#6B0F24", "#2A7F62"),
        new("Linen & Navy", "light", "#EFE8DC", "#14213D", "#E85D04"),
        new("Butter & Brick", "light", "#FBF0C4", "#7A2E12", "#2D5AA0"),
        new("Lilac & Charcoal", "light", "#E6DEF5", "#2B2B38", "#7D3CFF"),
        new("Sky & Slate", "light", "#DCEBF7", "#24323F", "#E36414"),
        new("Sand & Teal", "light", "#ECDCC0", "#0B4F53", "#A4161A"),
        new("Snow & Cobalt", "light", "#FBFBFD", "#0A2F8F", "#FF3D7F"),
        new("Pistachio & Cocoa", "light", "#E3EDC8", "#3E2516", "#C2185B"),
        new("Peach & Indigo", "light", "#FDE2CF", "#2C1A6B", "#008C7A"),
        new("Bone & Oxblood", "light", "#ECE6DA", "#4A0D0D", "#3C6E71"),
        new("Midnight & Gold", "dark", "#0D1326", "#F2C14E", "#4ECDC4"),
        new("Espresso & Cream", "dark", "#1E1410", "#F1E3C8", "#E07A3F"),
        new("Deep Sea & Coral", "dark", "#071E26", "#FF8A71", "#7BDFF2"),
        new("Aubergine & Peach", "dark", "#24112A", "#FFCBA4", "#9EF01A"),
        new("Pine & Birch", "dark", "#0F2218", "#E9E4D4", "#F4A259"),
        new("Graphite & Lime", "dark", "#1B1D1F", "#C6F432", "#FF5D8F"),
        new("Oxblood & Ivory", "dark", "#2A0A0E", "#F6EEDF", "#D9A441"),
        new("Navy & Salmon", "dark", "#0E1A33", "#FFA69E", "#A8DADC"),
        new("Charcoal & Ice", "dark", "#151719", "#D8F3FF", "#FF9F1C"),
        new("Moss & Saffron", "dark", "#1A2412", "#F7C548", "#C06C84"),
        new("Ink & Rose", "dark", "#10101A", "#FFB3C6", "#80FFDB"),
        new("Cocoa & Mint", "dark", "#2B1D16", "#B8F2D0", "#FF7B54"),
        new("Fog", "low contrast", "#C9CCC8", "#5A605A", "#7F8F9F"),
        new("Dusk Haze", "low contrast", "#3B3A47", "#A5A2B8", "#C8A2C8"),
        new("Sage Murmur", "low contrast", "#B7C4AE", "#4F5F47", "#8A6F5A"),
        new("Clay Whisper", "low contrast", "#D6B8A4", "#7A5440", "#5F7F7A"),
        new("Slate Hush", "low contrast", "#2E3A44", "#8FA3B3", "#B9A37E"),
        new("Oatmeal", "low contrast", "#E2D8C6", "#7D7262", "#9C8A6A"),
        new("Pewter", "low contrast", "#55585C", "#BFC3C8", "#D4C8A8"),
        new("Lavender Mist", "low contrast", "#D3CDE3", "#6E6488", "#8C7AA8"),
        new("Black & Yellow", "high contrast", "#000000", "#FFE600", "#00E5FF"),
        new("Paper White & Black", "high contrast", "#FFFFFF", "#000000", "#D00000"),
        new("Phosphor Green", "high contrast", "#000000", "#33FF33", "#FFFFFF"),
        new("Amber Terminal", "high contrast", "#0A0600", "#FFB000", "#FF4500"),
        new("Cyan on Black", "high contrast", "#000000", "#00FFFF", "#FF00FF"),
        new("Hazard", "high contrast", "#FFD400", "#000000", "#C1121F"),
        new("White on Royal", "high contrast", "#001A9E", "#FFFFFF", "#FFD60A"),
        new("Red Alert", "high contrast", "#1A0000", "#FF2A2A", "#FFFFFF"),
        new("Game Boy", "retro", "#9BBC0F", "#0F380F", "#306230"),
        new("CGA Magenta", "retro", "#000000", "#FF55FF", "#55FFFF"),
        new("Commodore", "retro", "#40318D", "#BDB8FF", "#FFFFFF"),
        new("Blueprint", "retro", "#0B3D91", "#E8F1FF", "#FFCC00"),
        new("Teletext", "retro", "#000000", "#FFFF00", "#FF0000"),
        new("Mac Classic", "retro", "#FFFFFF", "#111111", "#8A8A8A"),
        new("Vaporwave", "neon", "#1A0B2E", "#FF71CE", "#01CDFE"),
        new("Outrun", "neon", "#0D0221", "#FF6AD5", "#FFFB96"),
        new("Acid", "neon", "#0B0B0B", "#B6FF00", "#FF0080"),
        new("Tron", "neon", "#000B14", "#6FF7FF", "#FF9E00"),
        new("Cyber Lime on Violet", "neon", "#2A0F4A", "#D6FF3A", "#FF4D6D"),
        new("Terracotta", "earth", "#A94F2C", "#FBE9D0", "#F2C14E"),
        new("Desert Noon", "earth", "#E9C891", "#5A3214", "#1B6F7A"),
        new("Olive Grove", "earth", "#3D4325", "#EFE6C8", "#E09F3E"),
        new("Rust & Denim", "earth", "#2B3A55", "#F0A35E", "#E8E4D9"),
        new("Mushroom", "earth", "#9A8877", "#1F1813", "#F3E9DC"),
        new("Sienna", "earth", "#5E2C12", "#FFD9B3", "#8FD694"),
        new("Bubblegum", "pastel", "#FFD6E8", "#7A0F4F", "#006D77"),
        new("Sherbet", "pastel", "#FFE5B4", "#A1361A", "#5E60CE"),
        new("Cotton Candy", "pastel", "#D8E7FF", "#5B1865", "#FF5C8A"),
        new("Pistachio Cream", "pastel", "#E5F5D5", "#2F5D1E", "#D95D39"),
        new("Lemon Drop", "pastel", "#FFF7B2", "#5C4400", "#E5383B"),
        new("Sepia", "monochrome", "#EFE0C5", "#5B3A1A", "#8A5A2B"),
        new("All Green", "monochrome", "#0C2A14", "#9FF0B0", "#4ADE80"),
        new("All Blue", "monochrome", "#E3EEFC", "#0B3C7A", "#2F7DE1"),
        new("All Red", "monochrome", "#2A0606", "#FFB4B4", "#FF4D4D"),
        new("All Purple", "monochrome", "#1D0F33", "#D9C2FF", "#A46BFF"),
        new("Greyscale", "monochrome", "#2B2B2B", "#E6E6E6", "#9A9A9A"),
        new("Risograph", "print", "#F4EFE4", "#C8155F", "#0078BF"),
        new("Bauhaus", "print", "#F2EDE1", "#111111", "#E63946"),
        new("Mondrian", "print", "#FFFFFF", "#1D3557", "#FFBE0B"),
        new("Newsprint", "print", "#E8E4D8", "#2A2A2A", "#B5179E"),
        new("Klimt", "print", "#1A1408", "#E8C35A", "#5FA8D3"),
    };

    public static GooseTheme? ByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (GooseTheme theme in Gallery)
            if (string.Equals(theme.Name, name.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return theme;
        return null;
    }

    // Same linear mix goose tab_colors._mix uses.
    public static string Mix(string a, string b, double t)
    {
        string ha = ThemeSettings.NormalizeHex(a, "#000000");
        string hb = ThemeSettings.NormalizeHex(b, "#000000");
        int Channel(int i)
        {
            int va = Convert.ToInt32(ha.Substring(i, 2), 16);
            int vb = Convert.ToInt32(hb.Substring(i, 2), 16);
            return (int)Math.Round(va + (vb - va) * t);
        }
        return "#" + Channel(1).ToString("X2") +
               Channel(3).ToString("X2") + Channel(5).ToString("X2");
    }
}
