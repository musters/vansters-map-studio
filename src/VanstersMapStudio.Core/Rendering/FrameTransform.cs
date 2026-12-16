using System;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

public readonly record struct PixelPoint(double X, double Y);

// North-up physical pixels, measured from the top-left outer edge of the frame.
public sealed class FrameTransform
{
    private readonly FrameCamera _camera;
    private readonly PixelPoint _center;

    public FrameTransform(FrameCamera camera, FrameSize size)
    {
        if (!double.IsFinite(camera.Center.Easting) || !double.IsFinite(camera.Center.Northing)
            || !double.IsFinite(camera.MetresPerPixel) || camera.MetresPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(camera));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        _camera = camera;
        _center = new(size.Width / 2d, size.Height / 2d);
    }

    public PixelPoint WorldToScreen(MapPoint point)
    {
        double x = _center.X + (point.Easting - _camera.Center.Easting) / _camera.MetresPerPixel;
        double y = _center.Y - (point.Northing - _camera.Center.Northing) / _camera.MetresPerPixel;
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new ArgumentOutOfRangeException(nameof(point), "Point lies outside the camera range.");
        return new(x, y);
    }
}
