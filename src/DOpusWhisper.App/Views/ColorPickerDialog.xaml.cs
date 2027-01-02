using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DOpusWhisper.Core.Services;

namespace DOpusWhisper.App.Views;

public partial class ColorPickerDialog : Window
{
    private readonly List<Border> _swatchBorders = [];
    private bool _suppressSync;

    public string SelectedColorHex { get; private set; } = SpeakerColorPalette.Palette[0];

    public ColorPickerDialog(string speakerName, string? initialHex, double uiScale = 1.0)
    {
        InitializeComponent();

        var scale = Math.Clamp(uiScale, 0.85, 1.60);
        DialogScaleTransform.ScaleX = scale;
        DialogScaleTransform.ScaleY = scale;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(work.Width * 0.90, 400 * scale);
        Height = Math.Min(work.Height * 0.90, 420 * scale);

        PreviewLabel.Text = string.IsNullOrWhiteSpace(speakerName) ? "Speaker" : speakerName;

        BuildSwatches();

        var normalized = SpeakerColorPalette.NormalizeHex(initialHex) ?? SpeakerColorPalette.Palette[0];
        ApplyHex(normalized, updateHexBox: true, updateSliders: true);
    }

    private void BuildSwatches()
    {
        SwatchesGrid.Children.Clear();
        _swatchBorders.Clear();

        foreach (var hex in SpeakerColorPalette.Swatches)
        {
            if (!SpeakerColorPalette.TryParseRgb(hex, out var r, out var g, out var b)) continue;

            var swatch = new Border
            {
                Height = 26,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromRgb(r, g, b)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x36, 0x3C, 0x49)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Tag = hex,
                ToolTip = hex
            };

            swatch.MouseLeftButtonDown += (_, _) => ApplyHex(hex, updateHexBox: true, updateSliders: true);
            _swatchBorders.Add(swatch);
            SwatchesGrid.Children.Add(swatch);
        }
    }

    private void OnRgbSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSync) return;

        var r = (byte)Math.Round(RedSlider.Value);
        var g = (byte)Math.Round(GreenSlider.Value);
        var b = (byte)Math.Round(BlueSlider.Value);
        var hex = $"#{r:X2}{g:X2}{b:X2}";
        ApplyHex(hex, updateHexBox: true, updateSliders: false);
    }

    private void OnHexTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSync) return;

        var normalized = SpeakerColorPalette.NormalizeHex(HexTextBox.Text);
        if (normalized is not null)
        {
            ApplyHex(normalized, updateHexBox: false, updateSliders: true);
        }
    }

    private void ApplyHex(string normalizedHex, bool updateHexBox, bool updateSliders)
    {
        if (!SpeakerColorPalette.TryParseRgb(normalizedHex, out var r, out var g, out var b)) return;

        SelectedColorHex = normalizedHex;
        _suppressSync = true;
        try
        {
            if (updateSliders)
            {
                RedSlider.Value = r;
                GreenSlider.Value = g;
                BlueSlider.Value = b;
            }
            RedValueText.Text = r.ToString();
            GreenValueText.Text = g.ToString();
            BlueValueText.Text = b.ToString();

            if (updateHexBox)
            {
                HexTextBox.Text = normalizedHex;
            }

            var bg = new SolidColorBrush(Color.FromRgb(r, g, b));
            bg.Freeze();
            var fg = SpeakerColorPalette.IsLightColor(normalizedHex)
                ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A))
                : Brushes.White;

            PreviewPill.Background = bg;
            PreviewLabel.Foreground = fg;
            HexPreviewBox.Background = bg;

            foreach (var border in _swatchBorders)
            {
                var isSelected = border.Tag is string tag &&
                                 string.Equals(tag, normalizedHex, StringComparison.OrdinalIgnoreCase);
                border.BorderBrush = isSelected
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromRgb(0x36, 0x3C, 0x49));
                border.BorderThickness = new Thickness(isSelected ? 2 : 1);
            }
        }
        finally
        {
            _suppressSync = false;
        }
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
