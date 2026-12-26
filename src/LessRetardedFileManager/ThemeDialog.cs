using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace LessRetardedFileManager;

// Appearance dialog: transparency slider + presets, full color
// picking, picture-mapped text and background with live
// preview on the real window behind the dialog. Cancel puts
// the previous theme back exactly.
public sealed class ThemeDialog : Form
{
    private readonly ThemeSettings _working;
    private readonly Action<ThemeSettings> _preview;
    private readonly TrackBar _opacity = new TrackBar();
    private readonly Label _opacityLabel = new Label();
    private readonly Label _warning = new Label();
    private readonly PictureLabel _sample = new PictureLabel();
    private readonly List<Action> _colorRefreshers = new List<Action>();
    private readonly List<ThemeCard> _cards = new List<ThemeCard>();
    private readonly Label _wearing = new Label();

    public ThemeSettings Result => _working;

    public ThemeDialog(ThemeSettings current,
        Action<ThemeSettings> preview)
    {
        _working = ThemeSettings.Deserialize(current.Serialize())
            ?? ThemeSettings.HousePlum();
        _preview = preview;
        Text = "Appearance - Less Retarded File Manager";
        Size = new Size(1024, 740);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = HouseTheme.Wash;
        ForeColor = HouseTheme.Text;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;

        int y = 16;
        AddHeading("TRANSPARENCY", ref y);
        _opacity.Minimum = 35;
        _opacity.Maximum = 100;
        _opacity.Value = (int)Math.Round(_working.Opacity * 100);
        _opacity.TickFrequency = 5;
        _opacity.SetBounds(16, y, 380, 36);
        _opacity.ValueChanged += (s, e) =>
        {
            _working.Opacity = _opacity.Value / 100.0;
            UpdateOpacityLabel();
            PushPreview();
        };
        Controls.Add(_opacity);
        _opacityLabel.SetBounds(406, y + 6, 120, 24);
        _opacityLabel.ForeColor = HouseTheme.Text;
        _opacityLabel.Font = HouseTheme.HouseFont(16f);
        Controls.Add(_opacityLabel);
        y += 44;
        int presetX = 16;
        foreach (var (name, opacity) in ThemeSettings.OpacityPresets)
        {
            Button b = HouseTheme.FlatButton(name, 14f);
            b.SetBounds(presetX, y, 168, 34);
            double captured = opacity;
            b.Click += (s, e) =>
            {
                _opacity.Value = (int)Math.Round(captured * 100);
            };
            Controls.Add(b);
            presetX += 176;
        }
        y += 48;

        AddHeading("COLOR", ref y);
        AddColorRow("Text / foreground", () => _working.ForegroundHex,
            hex => _working.ForegroundHex = hex, ref y);
        AddColorRow("Background", () => _working.BackgroundHex,
            hex => _working.BackgroundHex = hex, ref y);
        AddColorRow("Panels / panes", () => _working.PanelHex,
            hex => _working.PanelHex = hex, ref y);
        AddColorRow("Accent", () => _working.AccentHex,
            hex => _working.AccentHex = hex, ref y);
        y += 6;

        AddHeading("PICTURE-MAPPED TEXT AND BACKGROUND", ref y);
        AddPictureRow("Text picture",
            () => _working.TextPicturePath,
            path => _working.TextPicturePath = path, ref y);
        AddPictureRow("Background picture",
            () => _working.BackgroundPicturePath,
            path => _working.BackgroundPicturePath = path, ref y);
        var fitLabel = new Label
        {
            Text = "Background fit",
            ForeColor = HouseTheme.Text,
            Font = HouseTheme.HouseFont(15f),
        };
        fitLabel.SetBounds(16, y + 4, 170, 24);
        Controls.Add(fitLabel);
        var fit = new ComboBox();
        HouseTheme.StyleCombo(fit, 15f);
        fit.Items.AddRange(new object[] { "Stretch", "Tile", "Center" });
        fit.SelectedIndex = (int)_working.BackgroundFit;
        fit.SetBounds(196, y, 170, 32);
        fit.SelectedIndexChanged += (s, e) =>
        {
            _working.BackgroundFit = (PictureFit)fit.SelectedIndex;
            PushPreview();
        };
        Controls.Add(fit);
        y += 44;

        _sample.Text = "LESS RETARDED\nFILE MANAGER *";
        _sample.Font = HouseTheme.HouseFont(30f);
        _sample.ForeColor = HouseTheme.Text;
        _sample.SetBounds(16, y, 512, 76);
        _sample.SetPicture(_working.TextPicturePath);
        Controls.Add(_sample);
        y += 84;

        _warning.ForeColor = HouseTheme.AccentSoft;
        _warning.Font = HouseTheme.HouseFont(14f);
        _warning.AutoSize = false;
        _warning.SetBounds(16, y, 512, 44);
        Controls.Add(_warning);
        y += 50;

        Button reset = HouseTheme.FlatButton("HOUSE PLUM", 15f);
        reset.SetBounds(16, y, 160, 42);
        reset.Click += (s, e) =>
        {
            ThemeSettings plum = ThemeSettings.HousePlum();
            _working.Opacity = plum.Opacity;
            _working.ForegroundHex = plum.ForegroundHex;
            _working.BackgroundHex = plum.BackgroundHex;
            _working.PanelHex = plum.PanelHex;
            _working.AccentHex = plum.AccentHex;
            _working.TextPicturePath = "";
            _working.BackgroundPicturePath = "";
            _working.ThemeName = "";
            _opacity.Value = (int)Math.Round(plum.Opacity * 100);
            _sample.SetPicture("");
            RefreshColorRows();
            PushPreview();
            Refresh();
        };
        Controls.Add(reset);
        Button ok = HouseTheme.FlatButton("KEEP IT", 16f);
        ok.SetBounds(330, y, 100, 42);
        ok.DialogResult = DialogResult.OK;
        Controls.Add(ok);
        Button cancel = HouseTheme.FlatButton("CANCEL", 16f);
        cancel.SetBounds(438, y, 100, 42);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        AddGallery();
        UpdateOpacityLabel();
        UpdateWarning();
    }

    private void AddHeading(string text, ref int y)
    {
        var label = new Label
        {
            Text = text,
            ForeColor = HouseTheme.AccentSoft,
            Font = HouseTheme.HouseFont(17f),
            AutoSize = false,
        };
        label.SetBounds(16, y, 512, 26);
        Controls.Add(label);
        y += 32;
    }

    private void AddColorRow(string name, Func<string> get,
        Action<string> set, ref int y)
    {
        var label = new Label
        {
            Text = name,
            ForeColor = HouseTheme.Text,
            Font = HouseTheme.HouseFont(15f),
        };
        label.SetBounds(16, y + 4, 190, 24);
        Controls.Add(label);
        var swatch = new Panel
        {
            BackColor = TabColors.Parse(get()),
            BorderStyle = BorderStyle.FixedSingle,
        };
        swatch.SetBounds(216, y, 54, 32);
        Controls.Add(swatch);
        var hexBox = new TextBox { Text = get() };
        HouseTheme.StyleTextBox(hexBox, 15f);
        hexBox.SetBounds(280, y, 110, 32);
        Controls.Add(hexBox);
        Button pick = HouseTheme.FlatButton("PICK", 14f);
        pick.SetBounds(400, y, 100, 32);
        pick.Click += (s, e) =>
        {
            using var dialog = new ColorDialog
            {
                Color = TabColors.Parse(get()),
                FullOpen = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            string hex = "#" + dialog.Color.R.ToString("X2") +
                         dialog.Color.G.ToString("X2") +
                         dialog.Color.B.ToString("X2");
            set(hex);
            _working.ThemeName = "";
            hexBox.Text = hex;
            swatch.BackColor = dialog.Color;
            PushPreview();
        };
        Controls.Add(pick);
        hexBox.Leave += (s, e) =>
        {
            string hex = ThemeSettings.NormalizeHex(hexBox.Text, get());
            set(hex);
            _working.ThemeName = "";
            hexBox.Text = hex;
            swatch.BackColor = TabColors.Parse(hex);
            PushPreview();
        };
        _colorRefreshers.Add(() =>
        {
            hexBox.Text = get();
            swatch.BackColor = TabColors.Parse(get());
        });
        y += 40;
    }

    private void AddPictureRow(string name, Func<string> get,
        Action<string> set, ref int y)
    {
        var label = new Label
        {
            Text = name,
            ForeColor = HouseTheme.Text,
            Font = HouseTheme.HouseFont(15f),
        };
        label.SetBounds(16, y + 4, 150, 24);
        Controls.Add(label);
        var pathBox = new TextBox { Text = get(), ReadOnly = true };
        HouseTheme.StyleTextBox(pathBox, 13f);
        pathBox.SetBounds(176, y, 220, 32);
        Controls.Add(pathBox);
        Button browse = HouseTheme.FlatButton("PICTURE...", 14f);
        browse.SetBounds(406, y, 110, 32);
        browse.Click += (s, e) =>
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|" +
                         "All files|*.*",
                Title = name,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            set(dialog.FileName);
            pathBox.Text = dialog.FileName;
            _sample.SetPicture(_working.TextPicturePath);
            PushPreview();
        };
        Controls.Add(browse);
        Button clear = HouseTheme.FlatButton("X", 14f);
        clear.SetBounds(522 - 16, y, 32, 32);
        clear.Click += (s, e) =>
        {
            set("");
            pathBox.Text = "";
            _sample.SetPicture(_working.TextPicturePath);
            PushPreview();
        };
        Controls.Add(clear);
        y += 40;
    }

    // Build 8: goose-qt Tab Colours gallery, exact palettes.
    // Click a card = whole-app theme, live preview behind the
    // dialog; KEEP IT persists to theme.json, CANCEL restores.
    // Transparency + picture layers survive the switch.
    private void AddGallery()
    {
        var heading = new Label
        {
            Text = "GOOSE TAB COLOURS (" + GooseThemes.Gallery.Length + ")",
            ForeColor = HouseTheme.AccentSoft,
            Font = HouseTheme.HouseFont(17f),
            AutoSize = false,
        };
        heading.SetBounds(576, 16, 420, 26);
        Controls.Add(heading);
        _wearing.ForeColor = HouseTheme.Text;
        _wearing.Font = HouseTheme.HouseFont(14f);
        _wearing.AutoSize = false;
        _wearing.SetBounds(576, 44, 420, 24);
        Controls.Add(_wearing);
        var flow = new FlowLayoutPanel
        {
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = HouseTheme.Wash,
        };
        flow.SetBounds(576, 72, 420, 612);
        HouseTheme.Untheme(flow);
        foreach (GooseTheme theme in GooseThemes.Gallery)
        {
            var card = new ThemeCard(theme)
            {
                Width = 392,
                Height = 104,
                Margin = new Padding(4),
                Cursor = Cursors.Hand,
            };
            GooseTheme captured = theme;
            card.Click += (s, e) =>
            {
                captured.ApplyTo(_working);
                RefreshColorRows();
                PushPreview();
            };
            _cards.Add(card);
            flow.Controls.Add(card);
        }
        Controls.Add(flow);
        UpdateWearing();
    }

    private void RefreshColorRows()
    {
        foreach (Action refresh in _colorRefreshers) refresh();
    }

    private void UpdateWearing()
    {
        _wearing.Text = _working.ThemeName.Length > 0
            ? "Wearing: " + _working.ThemeName
            : "Wearing: house plum / hand-picked";
        foreach (ThemeCard card in _cards)
        {
            card.IsWearing = string.Equals(card.Theme.Name,
                _working.ThemeName, StringComparison.OrdinalIgnoreCase);
            card.Invalidate();
        }
    }

    private void UpdateOpacityLabel() =>
        _opacityLabel.Text = _opacity.Value + "%";

    private void UpdateWarning() =>
        _warning.Text = _working.ContrastWarning() ?? "";

    private void PushPreview()
    {
        _working.Normalize();
        UpdateWarning();
        UpdateWearing();
        _sample.ForeColor = TabColors.Parse(_working.ForegroundHex);
        _sample.SetPicture(_working.TextPicturePath);
        _sample.Invalidate();
        _preview(_working);
    }
}

// One goose Tab Colours card, painted like the goose gallery:
// name, family + contrast, quick brown fox, Button / accent /
// selected chips in the scheme's own colors.
public sealed class ThemeCard : Panel
{
    public GooseTheme Theme { get; }
    public bool IsWearing { get; set; }

    public ThemeCard(GooseTheme theme)
    {
        Theme = theme;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color bg = TabColors.Parse(Theme.BackgroundHex);
        Color text = TabColors.Parse(Theme.TextHex);
        Color accent = TabColors.Parse(Theme.AccentHex);
        Color panel = TabColors.Parse(Theme.PanelHex);
        Color selected = TabColors.Parse(Theme.SelectedHex);
        using (var brush = new SolidBrush(bg))
            g.FillRectangle(brush, ClientRectangle);
        using (var pen = new Pen(IsWearing ? accent : panel,
                   IsWearing ? 3f : 1f))
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        using Font nameFont = HouseTheme.HouseFont(19f);
        using Font smallFont = HouseTheme.HouseFont(14f);
        TextRenderer.DrawText(g, Theme.Name, nameFont,
            new Rectangle(12, 6, Width - 24, 26), text,
            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g,
            Theme.Family + "  -  contrast " +
            Theme.Contrast.ToString("0.00") + ":1" +
            (IsWearing ? "  -  WEARING" : ""),
            smallFont, new Rectangle(12, 32, Width - 24, 20),
            TabColors.Blend(text, bg, 0.25),
            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g,
            "The quick brown fox, 0123456789", smallFont,
            new Rectangle(12, 52, Width - 24, 20), text,
            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        Chip(g, "Button", 12, panel, text, smallFont);
        TextRenderer.DrawText(g, "accent", smallFont,
            new Rectangle(96, 78, 70, 20), accent,
            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        Chip(g, "selected", 168, selected, text, smallFont);
    }

    private static void Chip(Graphics g, string label, int x,
        Color fill, Color text, Font font)
    {
        var rect = new Rectangle(x, 76, 76, 22);
        using (var brush = new SolidBrush(fill))
            g.FillRectangle(brush, rect);
        TextRenderer.DrawText(g, label, font, rect, text,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
