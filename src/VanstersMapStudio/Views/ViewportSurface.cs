using System;
using System.Windows;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Views;

// WPF input uses device-independent units. The renderer uses bitmap pixels.
public sealed class ViewportSurface
{
    private const int MaxFrameSide = 4096;
    private readonly Size _layout;
    public FrameSize Frame { get; }

    public ViewportSurface(Size layout, DpiScale dpi)
    {
        if (layout.Width <= 0 || layout.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(layout));
        _layout = layout;
        double width = layout.Width * dpi.DpiScaleX;
        double height = layout.Height * dpi.DpiScaleY;
        double scale = Math.Min(1, MaxFrameSide / Math.Max(width, height));
        Frame = new FrameSize(Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
    }

    public PixelPoint ToPixel(Point point) =>
        new(point.X * Frame.Width / _layout.Width, point.Y * Frame.Height / _layout.Height);

    public Rect ToRect(PixelBounds bounds) => new(
        new Point(bounds.Left * _layout.Width / Frame.Width, bounds.Top * _layout.Height / Frame.Height),
        new Point(bounds.Right * _layout.Width / Frame.Width, bounds.Bottom * _layout.Height / Frame.Height));
}
