using System;
using System.Globalization;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

// All measurements refer to target pixels, independent of the preview bitmap's resolution.
public sealed record OverlayPlacement(double Left, double Top, double Width, double Height,
    double ScalePercent, double AreaPercent, bool Limited)
{
    private const double SuggestedFraction = 0.10;

    public static OverlayPlacement Calculate(FrameSize source, FrameSize target, SafeMargins margins,
        double? scalePercent, double fromLeft, double fromBottom)
    {
        if (source.Width <= 0 || source.Height <= 0 || scalePercent is <= 0 ||
            !double.IsFinite(scalePercent ?? 1) || fromLeft is not (>= 0 and <= 100) ||
            fromBottom is not (>= 0 and <= 100))
            throw new ArgumentException("Invalid overlay dimensions, scale or position.");

        var safe = margins.Action(target);
        double availableWidth = safe.Right - safe.Left, availableHeight = safe.Bottom - safe.Top;
        double targetArea = (double)target.Width * target.Height;
        double suggested = Math.Sqrt(SuggestedFraction * targetArea / source.Width / source.Height);
        double fit = Math.Min(availableWidth / source.Width, availableHeight / source.Height);
        double requested = scalePercent / 100 ?? suggested;
        double scale = Math.Min(fit, requested);
        double width = source.Width * scale, height = source.Height * scale;
        return new(safe.Left + (availableWidth - width) * fromLeft / 100,
            safe.Bottom - height - (availableHeight - height) * fromBottom / 100,
            width, height, scale * 100, width * height / targetArea * 100, requested > fit);
    }
}

public sealed class OverlayPlacementViewModel(FrameSize target, SafeMargins margins) : ObservableObject
{
    // Keep guide strokes legible as the Viewbox scales the entire target to the window.
    public const double CanvasWidth = 640;
    public double CanvasHeight => target.Height * CanvasWidth / target.Width;
    public SafeMargins Margins => margins;
    public string Scale { get; set { if (SetProperty(ref field, value)) Refresh(); } } = "";
    public string FromLeft { get; set { if (SetProperty(ref field, value)) Refresh(); } } = "0";
    public string FromBottom { get; set { if (SetProperty(ref field, value)) Refresh(); } } = "0";
    public string Summary { get; private set => SetProperty(ref field, value); } = "";
    public System.Windows.Rect Display { get; private set => SetProperty(ref field, value); }
    private FrameSize _source;

    internal void SetSize(string? width, string? height)
    {
        int.TryParse(width, out int w);
        int.TryParse(height, out int h);
        _source = new(w, h);
        Refresh();
    }

    private void Refresh()
    {
        Display = default;
        if (_source.Width <= 0 || _source.Height <= 0)
        {
            Summary = "Enter positive minimap dimensions on the Minimap tab.";
            return;
        }

        double? scale = null;
        if (!string.IsNullOrWhiteSpace(Scale))
        {
            if (!Number(Scale, out double percent) || percent <= 0)
            {
                Summary = "Enter a positive scale or clear it for the suggested size.";
                return;
            }
            scale = percent;
        }
        if (!Number(FromLeft, out double x) || !Number(FromBottom, out double y) ||
            x is < 0 or > 100 || y is < 0 or > 100)
        {
            Summary = "Enter positions from 0 to 100 percent.";
            return;
        }

        var p = OverlayPlacement.Calculate(_source, target, margins, scale, x, y);
        double factor = CanvasWidth / target.Width;
        Display = new(p.Left * factor, p.Top * factor, p.Width * factor, p.Height * factor);
        Summary = $"PNG {_source.Width}×{_source.Height} px   ·   Target {target.Width}×{target.Height} px\n" +
            $"Displayed {p.Width:0.##}×{p.Height:0.##} px at {p.ScalePercent:0.##}%   ·   {p.AreaPercent:F1}% of frame" +
            (p.Limited ? " (limited to the action-safe area)" : "");

        static bool Number(string input, out double value) =>
            double.TryParse(input, NumberStyles.Float,
                CultureInfo.CurrentCulture, out value) && double.IsFinite(value);
    }
}
