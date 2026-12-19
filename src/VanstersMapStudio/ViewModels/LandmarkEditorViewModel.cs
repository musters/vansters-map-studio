using System;
using System.Globalization;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class LandmarkEditorViewModel : ObservableObject
{
    public Landmark Original { get; }
    public string Label { get; set; }
    public string Description { get; set; }
    public LandmarkIcon[] Icons { get; } = Enum.GetValues<LandmarkIcon>();
    public LandmarkIcon Icon { get; set; }
    public string Horizontal { get; set; }
    public string Vertical { get; set; }
    public string Fade { get; set; }
    public string Scale { get; set; }
    public string Hold { get; set; }
    public bool UseTheme { get; set => SetProperty(ref field, value); }
    public LayerColorViewModel Color { get; }
    public string ThemeSwatch { get; }
    public string? Error { get; internal set => SetProperty(ref field, value); }
    private Rgba _color;

    public LandmarkEditorViewModel(Landmark original, Rgba themeColor)
    {
        Original = original;
        Label = original.Name;
        var style = original.Style;
        Description = style.Description;
        Icon = style.Icon;
        Horizontal = style.OffsetX.ToString(CultureInfo.CurrentCulture);
        Vertical = style.OffsetY.ToString(CultureInfo.CurrentCulture);
        Fade = style.FadeMilliseconds.ToString(CultureInfo.CurrentCulture);
        Scale = style.ScaleMilliseconds.ToString(CultureInfo.CurrentCulture);
        Hold = style.HoldMilliseconds.ToString(CultureInfo.CurrentCulture);
        UseTheme = style.Color == null;
        ThemeSwatch = $"#{themeColor.R:X2}{themeColor.G:X2}{themeColor.B:X2}";
        _color = style.Color ?? themeColor with { A = 255 };
        Color = new("Icon color", _color, () => true, value => _color = value);
    }

    private static int Duration(string value, string name) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out int ms) && ms >= 0
            ? ms : throw new ArgumentException($"Enter zero or more whole milliseconds for {name}.");

    internal LandmarkStyle Build()
    {
        if (!UseTheme && Color.Error != null) throw new ArgumentException(Color.Error);
        if (!int.TryParse(Horizontal, NumberStyles.Integer, CultureInfo.CurrentCulture, out int x) ||
            !int.TryParse(Vertical, NumberStyles.Integer, CultureInfo.CurrentCulture, out int y))
            throw new ArgumentException("Enter whole pixel offsets for both axes.");
        return new LandmarkStyle
        {
            Icon = Icon, Color = UseTheme ? null : _color, OffsetX = x, OffsetY = y,
            FadeMilliseconds = Duration(Fade, "fade"),
            ScaleMilliseconds = Duration(Scale, "scale"),
            HoldMilliseconds = Duration(Hold, "hold"),
            Description = Description.ReplaceLineEndings("\n")
        };
    }
}
