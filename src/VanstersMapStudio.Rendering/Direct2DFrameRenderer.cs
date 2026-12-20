using System;
using System.Buffers;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using static VanstersMapStudio.Rendering.WindowsGraphics;

namespace VanstersMapStudio.Rendering;

// Frame surfaces and Direct2D targets are local to each call. Only the scoped
// export renderer borrows a fixed DirectWrite collection across calls.
public sealed class Direct2DFrameRenderer : IFrameRenderer
{
    private readonly nint _fonts;
    public Direct2DFrameRenderer() { }
    private Direct2DFrameRenderer(nint fonts) => _fonts = fonts;

    public sealed class FontSession : IFrameRenderer, IDisposable
    {
        private readonly Lock _gate = new();
        private readonly Owned _factory;
        private readonly Owned _collection;
        private readonly Direct2DFrameRenderer _renderer;

        public FontSession()
        {
            _factory = new Owned(DWriteCreateFactory(SharedWriteFactory, WriteFactory2, out var write), write);
            try { _collection = SystemFonts(write, refresh: true); }
            catch { _factory.Dispose(); throw; }
            _renderer = new(_collection.Handle);
        }

        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_collection.Handle == 0, this);
                return _renderer.Measure(text, font, token);
            }
        }

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_collection.Handle == 0, this);
                return _renderer.Render(scene, camera, size, state, destination, cancellationToken);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _collection.Dispose();
                _factory.Dispose();
            }
        }
    }

    // Apply one antialiased mask to the completed premultiplied image, including
    // any local-view strokes extending beyond the panel. No second frame buffer.
    private static void RoundCorners(Span<byte> pixels, FrameSize size, int radius, CancellationToken token)
    {
        int stride = size.Stride;
        for (int y = 0; y < radius; y++)
        {
            token.ThrowIfCancellationRequested();
            double dy = radius - y - 0.5;
            int top = y * stride, bottom = (size.Height - 1 - y) * stride;
            for (int x = 0; x < radius; x++)
            {
                double dx = radius - x - 0.5;
                double coverage = radius + 0.5 - Math.Sqrt(dx * dx + dy * dy);
                if (coverage >= 1) break;
                int alpha = (int)Math.Round(Math.Max(0, coverage) * 255);
                int left = x * FrameSize.BytesPerPixel, right = stride - left - FrameSize.BytesPerPixel;
                Mask(pixels, top + left, alpha);
                Mask(pixels, top + right, alpha);
                Mask(pixels, bottom + left, alpha);
                Mask(pixels, bottom + right, alpha);
            }
        }

        static void Mask(Span<byte> bytes, int offset, int alpha)
        {
            for (int i = offset; i < offset + FrameSize.BytesPerPixel; i++)
                bytes[i] = (byte)((bytes[i] * alpha + 127) / 255);
        }
    }

    public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var writing = new Owned(DWriteCreateFactory(SharedWriteFactory, WriteFactory2, out var write), write);
        return Text(write, text, font, token, pinnedFonts: _fonts);
    }

    public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
        Span<byte> destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegative(state.FrameIndex);
        var items = scene.InDrawOrder(state, cancellationToken);
        if (size.ByteCount != destination.Length)
            throw new ArgumentException("Expected one tightly packed BGRA frame.", nameof(destination));
        scene.Panel?.Layout.Validate(size);
        bool fadePanel = scene.Panel?.Layout.OpacityPercent < 100;
        var transform = new FrameTransform(camera, size);

        int init = CoInitializeEx(0, MultiThreadedApartment);
        // An existing STA is already initialized. Only balance calls that we own.
        if (init != ChangedApartment)
            Check(init);
        try
        {
            using var imaging = new Owned(CoCreateInstance(WicFactoryClass, 0, InProcessServer, WicFactory, out var wic), wic);
            using var factory = new Owned(D2D1CreateFactory(SingleThreadedFactory, D2DFactory, 0, out var d2d), d2d);
            using var writing = new Owned(DWriteCreateFactory(SharedWriteFactory, WriteFactory2, out var write), write);
            var labels = ImmutableArray.CreateBuilder<TextMeasurement>();
            using var surface = CreateSurface(wic, size);
            using var target = CreateTarget(d2d, surface.Handle);

            Begin(target.Handle, !fadePanel && scene.Display.Background == LayerDisplay.Full ? scene.Background : default);
            int result;
            try
            {
                DrawLayers();
            }
            finally
            {
                // End the batch on failures too, without masking the original exception.
                result = End(target.Handle);
            }
            Check(result);
            cancellationToken.ThrowIfCancellationRequested();
            CopyPixels(surface.Handle, size, destination);
            if (scene.Panel?.Layout.CornerRadius is > 0 and var radius)
                RoundCorners(destination, size, radius, cancellationToken);
            return new FontManifest(labels.ToImmutable());

            void DrawLayers()
            {
                // Fade the completed layer once, including overlaps between static
                // and animated strokes. Reuse one surface for all partial layers.
                using var cursor = items.GetEnumerator();
                bool more = cursor.MoveNext();
                Owned? buffer = null;
                Owned? labelBuffer = null;
                using var backing = fadePanel ? CreateLayer(target.Handle) : null;
                bool backingActive = backing != null;
                if (backing != null)
                    PushLayer(target.Handle, backing.Handle, size, scene.Panel!.Layout.OpacityPercent / 100f);
                try
                {
                    foreach (var layer in scene.Order.Layers)
                    {
                        // Composite the background and terrain together so opaque terrain
                        // cannot cover a faded fill or change the opacity of the route.
                        if (backingActive && layer is not (MapLayer.Background or MapLayer.Terrain))
                        {
                            PopLayer(target.Handle);
                            backingActive = false;
                        }
                        var display = scene.Display[layer];
                        if (!display.Draw) continue;
                        bool fill = layer == MapLayer.Background && (fadePanel || display != LayerDisplay.Full);
                        if (!fill && (!more || cursor.Current.Layer != layer)) continue;
                        bool fade = display.OpacityPercent < 100;
                        if (fade)
                        {
                            buffer ??= CreateLayer(target.Handle);
                            PushLayer(target.Handle, buffer.Handle, size, display.OpacityPercent / 100f);
                        }
                        try
                        {
                            if (fill) FillBackground(target.Handle, size, scene.Background);
                            while (more && cursor.Current.Layer == layer)
                            {
                                // Fade text and all overlapping halo strokes as one image.
                                if (cursor.Current is MapText { Opacity: < 1 } label)
                                {
                                    labelBuffer ??= CreateLayer(target.Handle);
                                    PushLayer(target.Handle, labelBuffer.Handle, size, label.Opacity);
                                    try { Draw(label); }
                                    finally { PopLayer(target.Handle); }
                                }
                                else Draw(cursor.Current);
                                more = cursor.MoveNext();
                            }
                        }
                        finally { if (fade) PopLayer(target.Handle); }
                    }
                }
                finally
                {
                    if (backingActive) PopLayer(target.Handle);
                    labelBuffer?.Dispose();
                    buffer?.Dispose();
                }
            }

            void Draw(DrawItem item)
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
                    case LandmarkSymbol symbol:
                        DrawLandmark(d2d, target.Handle, Project(symbol.Position), symbol);
                        break;
                    case AttributionBlock block:
                        const int minimumPixels = 16, hdPixels = 22, hdHeight = 1080, halo = 2;
                        var font = block.Font with { SizePixels = Math.Max(minimumPixels, hdPixels * (size.Height / (float)hdHeight)) };
                        labels.Add(Text(write, block.Text, font, cancellationToken, target.Handle, default,
                            new Rgba(255, 255, 255), halo, size, scene.Panel?.Content ?? block.Margins.Title(size), pinnedFonts: _fonts));
                        break;
                    case MapText label:
                        labels.Add(Text(write, label.Text, label.Font, cancellationToken,
                            target.Handle, Project(label.TopLeft), label.Color, label.HaloPixels, size,
                            panelArea: scene.Panel?.Content, placementGap: label.AutoPlacementGap, pinnedFonts: _fonts));
                        break;
                    default:
                        throw new ArgumentException("Unknown drawing item.");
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
