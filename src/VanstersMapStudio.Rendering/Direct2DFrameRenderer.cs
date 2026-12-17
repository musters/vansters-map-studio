using System;
using System.Buffers;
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
        var items = scene.InDrawOrder(state, cancellationToken);
        if (size.ByteCount != destination.Length)
            throw new ArgumentException("Expected one tightly packed BGRA frame.", nameof(destination));
        var transform = new FrameTransform(camera, size);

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
                Draw();
            }
            finally
            {
                // End the batch on failures too, without masking the original exception.
                result = End(target.Handle);
            }
            Check(result);
            cancellationToken.ThrowIfCancellationRequested();
            CopyPixels(surface.Handle, size, destination);

            void Draw()
            {
                foreach (var item in items)
                {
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
                        case ActivityMarker marker:
                            DrawMarker(d2d, target.Handle, Project(marker.Position), marker);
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

                if (route.Tip is { } tip && (tip.StartIndex < 0 || tip.StartIndex >= route.Points.Length - 1))
                    throw new ArgumentOutOfRangeException(nameof(route), "The progress tip must lie on a route leg.");
                int count = route.Tip is { } end ? end.StartIndex + 2 : route.Points.Length;
                var points = ArrayPool<Point>.Shared.Rent(count);
                try
                {
                    const int cancellationInterval = 1024;
                    for (int i = 0; i < count; i++)
                    {
                        if (i % cancellationInterval == 0)
                            cancellationToken.ThrowIfCancellationRequested();
                        points[i] = Project(i == count - 1 && route.Tip is { } active
                            ? active.Position : route.Points[i]);
                    }
                    Stroke(d2d, target.Handle, points.AsSpan(0, count), route);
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
            var pixel = transform.WorldToScreen(world);
            float x = (float)pixel.X;
            float y = (float)pixel.Y;
            if (!float.IsFinite(x) || !float.IsFinite(y))
                throw new ArgumentException("Point lies outside the representable camera range.");
            return new Point(x, y);
        }
    }
}
