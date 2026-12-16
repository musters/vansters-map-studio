using System;
using System.Buffers;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using static VanstersMapStudio.Rendering.WindowsGraphics;

namespace VanstersMapStudio.Rendering;

// Each synchronous call owns a single-threaded factory and all resources created from it.
// No COM pointer or pinned memory is retained between calls or shared by worker threads.
public sealed class Direct2DFrameRenderer : IFrameRenderer
{
    public void Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
        Span<byte> destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegative(state.FrameIndex);
        if (scene.Layers.IsDefault || state.Foreground.IsDefault)
            throw new ArgumentException("Initialize both layer collections.");
        if (size.ByteCount != destination.Length)
            throw new ArgumentException("Expected one tightly packed BGRA frame.", nameof(destination));
        if (!double.IsFinite(camera.Center.Easting) || !double.IsFinite(camera.Center.Northing)
            || !double.IsFinite(camera.MetresPerPixel) || camera.MetresPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(camera));

        int init = CoInitializeEx(0, MultiThreadedApartment);
        // An existing STA is already initialized. Only balance calls that we own.
        if (init != ChangedApartment)
            Check(init);
        try
        {
            using var imaging = new Owned(CoCreateInstance(WicFactoryClass, 0, InProcessServer, WicFactory, out var wic), wic);
            using var factory = new Owned(D2D1CreateFactory(SingleThreadedFactory, D2DFactory, 0, out var d2d), d2d);
            using var writing = new Owned(DWriteCreateFactory(SharedWriteFactory, WriteFactory, out var write), write);
            using var surface = CreateSurface(wic, size);
            using var target = CreateTarget(d2d, surface.Handle);

            Begin(target.Handle, scene.Background);
            int result;
            try
            {
                Draw(scene.Layers);
                Draw(state.Foreground);
            }
            finally
            {
                // End the batch on failures too, without masking the original exception.
                result = End(target.Handle);
            }
            Check(result);
            cancellationToken.ThrowIfCancellationRequested();
            CopyPixels(surface.Handle, size, destination);

            void Draw(ImmutableArray<DrawItem> items)
            {
                foreach (var item in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    switch (item)
                    {
                        case MapRaster raster:
                            var start = Project(raster.TopLeft);
                            var end = Project(raster.BottomRight);
                            if (start.X >= end.X || start.Y >= end.Y)
                                throw new ArgumentException("Raster extent must run from northwest to southeast.");
                            Raster(target.Handle, start, end, raster);
                            break;
                        case RouteStroke route:
                            DrawRoute(route);
                            break;
                        case MapText label:
                            if (string.IsNullOrWhiteSpace(label.FontFamily) || label.FontFamily.Contains('\0')
                                || string.IsNullOrEmpty(label.Text) || !float.IsFinite(label.FontSizePixels)
                                || label.FontSizePixels <= 0)
                                throw new ArgumentException("Invalid label text, font or size.");
                            Text(write, target.Handle, Project(label.TopLeft), size, label);
                            break;
                        default:
                            throw new ArgumentException("Unknown drawing item.");
                    }
                }
            }

            void DrawRoute(RouteStroke route)
            {
                if (route.Points.IsDefault || route.Points.Length < 2
                    || !float.IsFinite(route.WidthPixels) || route.WidthPixels <= 0)
                    throw new ArgumentException("A route stroke needs two points and a positive width.");

                var points = ArrayPool<Point>.Shared.Rent(route.Points.Length);
                try
                {
                    const int cancellationInterval = 1024;
                    for (int i = 0; i < route.Points.Length; i++)
                    {
                        if (i % cancellationInterval == 0)
                            cancellationToken.ThrowIfCancellationRequested();
                        points[i] = Project(route.Points[i]);
                    }
                    Stroke(d2d, target.Handle, points.AsSpan(0, route.Points.Length), route);
                }
                finally { ArrayPool<Point>.Shared.Return(points, clearArray: true); }
            }
        }
        finally
        {
            if (init >= 0)
                CoUninitialize();
        }

        Point Project(MapPoint world)
        {
            // Subtract the camera center in double precision before converting to physical pixels.
            float x = (float)(size.Width / 2d + (world.Easting - camera.Center.Easting) / camera.MetresPerPixel);
            float y = (float)(size.Height / 2d - (world.Northing - camera.Center.Northing) / camera.MetresPerPixel);
            if (!float.IsFinite(x) || !float.IsFinite(y))
                throw new ArgumentException("Point lies outside the representable camera range.");
            return new Point(x, y);
        }
    }
}
