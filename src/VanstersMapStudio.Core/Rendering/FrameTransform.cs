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

    public MapPoint ScreenToWorld(PixelPoint point)
    {
        double east = _camera.Center.Easting + (point.X - _center.X) * _camera.MetresPerPixel;
        double north = _camera.Center.Northing - (point.Y - _center.Y) * _camera.MetresPerPixel;
        if (!double.IsFinite(east) || !double.IsFinite(north))
            throw new ArgumentOutOfRangeException(nameof(point));
        return new MapPoint(east, north);
    }

    // A drag translates the map with the pointer, so the camera moves oppositely.
    public FrameCamera Pan(double deltaX, double deltaY) =>
        new(ScreenToWorld(new PixelPoint(_center.X - deltaX, _center.Y - deltaY)), _camera.MetresPerPixel);

    public FrameCamera ZoomAt(PixelPoint anchor, double metresPerPixel)
    {
        if (!double.IsFinite(metresPerPixel) || metresPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(metresPerPixel));
        double change = _camera.MetresPerPixel - metresPerPixel;
        var center = new MapPoint(_camera.Center.Easting + (anchor.X - _center.X) * change,
            _camera.Center.Northing - (anchor.Y - _center.Y) * change);
        if (!double.IsFinite(center.Easting) || !double.IsFinite(center.Northing))
            throw new ArgumentOutOfRangeException(nameof(anchor));
        return new FrameCamera(center, metresPerPixel);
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
