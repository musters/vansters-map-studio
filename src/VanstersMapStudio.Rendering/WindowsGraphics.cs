using System;
using System.Numerics;
using System.Runtime.InteropServices;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Rendering;

// Private Windows ABI bindings. Slots are zero-based and include inherited methods
// from IUnknown and ID2D1Resource. See d2d1.h, dwrite.h and wincodec.h.
internal static unsafe partial class WindowsGraphics
{
    internal static readonly Guid WicFactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    internal static readonly Guid WicFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    internal static readonly Guid D2DFactory = new("06152247-6f50-465a-9245-118bfd3b6007");
    internal static readonly Guid WriteFactory2 = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    private static readonly Guid Pbgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

    internal const int ChangedApartment = unchecked((int)0x80010106);
    internal const uint MultiThreadedApartment = 0;
    internal const uint InProcessServer = 1;
    internal const uint SingleThreadedFactory = 0;
    internal const uint SharedWriteFactory = 0;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern int CoInitializeEx(nint reserved, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern void CoUninitialize();

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d2d1.dll", ExactSpelling = true)]
    internal static extern int D2D1CreateFactory(uint type, in Guid iid, nint options, out nint factory);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwrite.dll", ExactSpelling = true)]
    internal static extern int DWriteCreateFactory(uint type, in Guid iid, out nint factory);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Point(float X, float Y);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(float Left, float Top, float Right, float Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Color(float R, float G, float B, float A)
    {
        internal Color(Rgba value) : this(value.R / 255f, value.G / 255f, value.B / 255f, value.A / 255f) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct BitmapProperties(uint Format, uint AlphaMode, float DpiX, float DpiY);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct TargetProperties(uint Type, BitmapProperties Bitmap, uint Usage, uint MinLevel);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SizeU(uint Width, uint Height);

    private const uint Bgra8Unorm = 87;
    private const uint Premultiplied = 1;
    private const float PixelDpi = 96;
    private static BitmapProperties PixelFormat => new(Bgra8Unorm, Premultiplied, PixelDpi, PixelDpi);

    private static void** Methods(nint instance) => *(void***)instance;

    internal static void Check(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr, -1);
    }

    // Each successful native creation transfers exactly one reference to this scope.
    internal sealed class Owned : IDisposable
    {
        internal nint Handle { get; private set; }

        internal Owned(int hr, nint handle)
        {
            Check(hr);
            Handle = handle != 0 ? handle : throw new InvalidOperationException("Missing native graphics object.");
        }

        public void Dispose()
        {
            if (Handle == 0)
                return;
            Marshal.Release(Handle);
            Handle = 0;
        }
    }

    internal static Owned CreateSurface(nint factory, FrameSize size)
    {
        const int createBitmap = 17;
        const uint cacheOnLoad = 2;
        var format = Pbgra32;
        nint handle;
        var create = (delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, uint, nint*, int>)Methods(factory)[createBitmap];
        int hr = create(factory, (uint)size.Width, (uint)size.Height, &format, cacheOnLoad, &handle);
        return new Owned(hr, handle);
    }

    internal static Owned CreateTarget(nint factory, nint surface)
    {
        const int createWicBitmapRenderTarget = 13;
        const uint software = 1;
        var properties = new TargetProperties(software, PixelFormat, 0, 0);
        nint handle;
        var create = (delegate* unmanaged[Stdcall]<nint, nint, TargetProperties*, nint*, int>)Methods(factory)[createWicBitmapRenderTarget];
        int hr = create(factory, surface, &properties, &handle);
        return new Owned(hr, handle);
    }

    internal static void Begin(nint target, Rgba background)
    {
        const int beginDraw = 48, setTextAntialiasMode = 34, clear = 47;
        const uint grayscale = 2;
        var color = new Color(background);
        var methods = Methods(target);
        ((delegate* unmanaged[Stdcall]<nint, void>)methods[beginDraw])(target);
        ((delegate* unmanaged[Stdcall]<nint, uint, void>)methods[setTextAntialiasMode])(target, grayscale);
        ((delegate* unmanaged[Stdcall]<nint, Color*, void>)methods[clear])(target, &color);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct LayerParameters(Rect Bounds, nint Mask, uint MaskAntialiasMode,
        Matrix3x2 MaskTransform, float Opacity, nint OpacityBrush, uint Options);

    internal static Owned CreateLayer(nint target)
    {
        const int createLayer = 13;
        nint handle;
        var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Methods(target)[createLayer];
        int hr = create(target, 0, &handle);
        return new Owned(hr, handle);
    }

    internal static void PushLayer(nint target, nint layer, FrameSize size, int opacityPercent)
    {
        const int pushLayer = 40;
        var parameters = new LayerParameters(new(0, 0, size.Width, size.Height), 0, 0,
            Matrix3x2.Identity, opacityPercent / 100f, 0, 0);
        ((delegate* unmanaged[Stdcall]<nint, LayerParameters*, nint, void>)Methods(target)[pushLayer])(
            target, &parameters, layer);
    }

    internal static void PopLayer(nint target)
    {
        const int popLayer = 41;
        ((delegate* unmanaged[Stdcall]<nint, void>)Methods(target)[popLayer])(target);
    }

    internal static void FillBackground(nint target, FrameSize size, Rgba color)
    {
        const int fillRectangle = 17;
        var bounds = new Rect(0, 0, size.Width, size.Height);
        using var brush = Brush(target, color);
        ((delegate* unmanaged[Stdcall]<nint, Rect*, nint, void>)Methods(target)[fillRectangle])(
            target, &bounds, brush.Handle);
    }

    internal static int End(nint target)
    {
        const int endDraw = 49;
        return ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Methods(target)[endDraw])(target, 0, 0);
    }

    internal static void CopyPixels(nint surface, FrameSize size, Span<byte> output)
    {
        const int copyPixels = 7;
        var copy = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, byte*, int>)Methods(surface)[copyPixels];
        fixed (byte* pixels = output)
            Check(copy(surface, 0, (uint)size.Stride, (uint)output.Length, pixels));
    }

    private static Owned Brush(nint target, Rgba value)
    {
        const int createSolidColorBrush = 8;
        var color = new Color(value);
        nint handle;
        var create = (delegate* unmanaged[Stdcall]<nint, Color*, nint, nint*, int>)Methods(target)[createSolidColorBrush];
        int hr = create(target, &color, 0, &handle);
        return new Owned(hr, handle);
    }

    internal static void Raster(nint target, Point topLeft, Point bottomRight, MapRaster raster) =>
        DrawPixels(target, topLeft, bottomRight, raster.Size, raster.PremultipliedBgra.AsSpan());

    private static void DrawPixels(nint target, Point topLeft, Point bottomRight, FrameSize size, ReadOnlySpan<byte> bgra)
    {
        // Direct2D receives a pointer and pitch but no source length.
        if (size.ByteCount != bgra.Length)
            throw new ArgumentException("Raster pixels do not match its dimensions.", nameof(bgra));
        const int createBitmap = 4, drawBitmap = 26;
        const uint linear = 1;
        var sourceSize = new SizeU((uint)size.Width, (uint)size.Height);
        var format = PixelFormat;
        var destination = new Rect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        var create = (delegate* unmanaged[Stdcall]<nint, SizeU, byte*, uint, BitmapProperties*, nint*, int>)Methods(target)[createBitmap];
        var draw = (delegate* unmanaged[Stdcall]<nint, nint, Rect*, float, uint, nint, void>)Methods(target)[drawBitmap];
        nint handle;
        int hr;
        fixed (byte* pixels = bgra)
            hr = create(target, sourceSize, pixels, (uint)size.Stride, &format, &handle);
        using var bitmap = new Owned(hr, handle);
        draw(target, bitmap.Handle, &destination, 1, linear, 0);
    }

    // D2D1_STROKE_STYLE_PROPERTIES, solid line. A moving tip ends flat at its exact position.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct StrokeProperties(uint StartCap, uint EndCap, uint DashCap,
        uint LineJoin, float MiterLimit, uint DashStyle, float DashOffset);

    private static Owned? CreateStrokeStyle(nint factory, StrokeCap cap, StrokeJoin join, bool partial)
    {
        if (cap == StrokeCap.Flat && join == StrokeJoin.Miter) return null;
        const int createStrokeStyle = 11;
        const float miterLimit = 10;
        uint nativeCap = cap switch
        {
            StrokeCap.Flat => 0, StrokeCap.Square => 1, StrokeCap.Round => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(cap))
        };
        uint nativeJoin = join switch
        {
            StrokeJoin.Miter => 0, StrokeJoin.Bevel => 1, StrokeJoin.Round => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(join))
        };
        var properties = new StrokeProperties(nativeCap, partial ? 0 : nativeCap, 0, nativeJoin, miterLimit, 0, 0);
        var create = (delegate* unmanaged[Stdcall]<nint, StrokeProperties*, float*, uint, nint*, int>)
            Methods(factory)[createStrokeStyle];
        nint handle;
        int hr = create(factory, &properties, null, 0, &handle);
        return new Owned(hr, handle);
    }

    private static Owned CreatePath(nint factory)
    {
        const int createPath = 10;
        nint handle;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Methods(factory)[createPath])(factory, &handle);
        return new Owned(hr, handle);
    }

    private static void WriteFigure(nint path, ReadOnlySpan<Point> points, bool solid)
    {
        const int open = 17, beginFigure = 5, addLines = 6, endFigure = 8, close = 9;
        const uint filled = 0, hollow = 1, openFigure = 0, closedFigure = 1;
        nint handle;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Methods(path)[open])(path, &handle);
        using (var sink = new Owned(hr, handle))
        {
            var methods = Methods(sink.Handle);
            ((delegate* unmanaged[Stdcall]<nint, Point, uint, void>)methods[beginFigure])(sink.Handle, points[0], solid ? filled : hollow);
            fixed (Point* rest = points[1..])
                ((delegate* unmanaged[Stdcall]<nint, Point*, uint, void>)methods[addLines])(sink.Handle, rest, (uint)points.Length - 1);
            ((delegate* unmanaged[Stdcall]<nint, uint, void>)methods[endFigure])(sink.Handle, solid ? closedFigure : openFigure);
            Check(((delegate* unmanaged[Stdcall]<nint, int>)methods[close])(sink.Handle));
        }
    }

    internal static void DrawLandmark(nint factory, nint target, Point center, LandmarkSymbol symbol)
    {
        const int fillGeometry = 23;
        const float innerRatio = 0.4f;
        if (!float.IsFinite(symbol.SizePixels) || symbol.SizePixels <= 0)
            throw new ArgumentOutOfRangeException(nameof(symbol));
        int count = symbol.Icon switch
        {
            LandmarkIcon.Star => 10,
            LandmarkIcon.Diamond or LandmarkIcon.Square => 4,
            LandmarkIcon.Triangle => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(symbol))
        };
        float rotation = symbol.Icon == LandmarkIcon.Square ? MathF.PI / 4 : 0;
        Span<Point> vertices = stackalloc Point[count];
        for (int i = 0; i < vertices.Length; i++)
        {
            float radius = symbol.SizePixels / 2;
            if (symbol.Icon == LandmarkIcon.Star && i % 2 != 0) radius *= innerRatio;
            var (sin, cos) = MathF.SinCos(rotation + i * MathF.Tau / count);
            vertices[i] = new(center.X + radius * sin, center.Y - radius * cos);
        }
        using var path = CreatePath(factory);
        WriteFigure(path.Handle, vertices, solid: true);
        using var brush = Brush(target, symbol.Color);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint, void>)Methods(target)[fillGeometry])(
            target, path.Handle, brush.Handle, 0);
    }

    internal static void Stroke(nint factory, nint target, ReadOnlySpan<Point> points, RouteStroke stroke)
    {
        const int drawGeometry = 22;
        using var path = CreatePath(factory);
        WriteFigure(path.Handle, points, solid: false);
        using var brush = Brush(target, stroke.Color);
        var draw = (delegate* unmanaged[Stdcall]<nint, nint, nint, float, nint, void>)Methods(target)[drawGeometry];
        using var style = CreateStrokeStyle(factory, stroke.Cap, stroke.Join, stroke.Tip.HasValue);
        draw(target, path.Handle, brush.Handle, stroke.WidthPixels, style?.Handle ?? 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Ellipse(Point Center, float RadiusX, float RadiusY);

    private static void DrawIcon(nint target, Point center, ActivityMarker marker, IconImage image)
    {
        // ID2D1RenderTarget::SetTransform. This renderer otherwise draws in device pixels.
        const int setTransform = 30;
        var set = (delegate* unmanaged[Stdcall]<nint, System.Numerics.Matrix3x2*, void>)Methods(target)[setTransform];
        var transform = System.Numerics.Matrix3x2.CreateRotation((float)marker.RotationRadians)
            * System.Numerics.Matrix3x2.CreateTranslation(center.X, center.Y);
        var identity = System.Numerics.Matrix3x2.Identity;
        float scale = marker.SizePixels / Math.Max(image.Size.Width, image.Size.Height);
        float x = image.Size.Width * scale / 2, y = image.Size.Height * scale / 2;
        set(target, &transform);
        try { DrawPixels(target, new(-x, -y), new(x, y), image.Size, image.PremultipliedBgra.AsSpan()); }
        finally { set(target, &identity); }
    }

    // Original pictograms in a 48-unit badge. Only the centre is transformed by the camera.
    internal static void DrawMarker(nint factory, nint target, Point center, ActivityMarker marker)
    {
        if (!float.IsFinite(marker.SizePixels) || marker.SizePixels <= 0 || !Enum.IsDefined(marker.Icon))
            throw new ArgumentException("Select a valid activity icon and positive pixel size.");
        if (!double.IsFinite(marker.RotationRadians))
            throw new ArgumentException("Marker rotation must be finite.");
        if (marker.Image is { } image)
        {
            DrawIcon(target, center, marker, image);
            return;
        }
        if (marker.Color.A == 0) return;
        const int drawLine = 15, fillEllipse = 21;
        const float diameter = 48, radius = diameter / 2;
        float scale = marker.SizePixels / diameter;
        var color = marker.Color;
        // Choose contrasting ink for both light and dark project themes.
        var ink = 299 * color.R + 587 * color.G + 114 * color.B >= 128000
            ? new Rgba(24, 30, 33, color.A) : new Rgba(255, 255, 255, color.A);
        using var badge = Brush(target, color);
        using var pen = Brush(target, ink);
        using var style = CreateStrokeStyle(factory, StrokeCap.Round, StrokeJoin.Round, false)!;
        var (sin, cos) = Math.SinCos(marker.RotationRadians);
        Point At(float x, float y)
        {
            float dx = (x - radius) * scale, dy = (y - radius) * scale;
            return new(center.X + (float)(dx * cos - dy * sin), center.Y + (float)(dx * sin + dy * cos));
        }
        void Dot(float x, float y, float r, nint brush)
        {
            var circle = new Ellipse(At(x, y), r * scale, r * scale);
            ((delegate* unmanaged[Stdcall]<nint, Ellipse*, nint, void>)Methods(target)[fillEllipse])
                (target, &circle, brush);
        }
        void Line(float x, float y, float u, float v, float width = 3)
        {
            ((delegate* unmanaged[Stdcall]<nint, Point, Point, nint, float, nint, void>)Methods(target)[drawLine])
                (target, At(x, y), At(u, v), pen.Handle, width * scale, style.Handle);
        }

        Dot(radius, radius, radius, badge.Handle);
        switch (marker.Icon)
        {
            case ActivityIcon.Hiking:
                Dot(26, 10, 3.5f, pen.Handle);
                Line(23, 17, 20, 26, 5);
                Line(17, 16, 15, 22, 4);
                Line(23, 17, 29, 22);
                Line(29, 22, 34, 20);
                Line(35, 16, 32, 37, 2);
                Line(20, 26, 13, 37, 4);
                Line(20, 26, 26, 30, 4);
                Line(26, 30, 27, 38, 4);
                break;
            case ActivityIcon.Canoe:
                Dot(23, 14, 3.5f, pen.Handle);
                Line(22, 20, 21, 26, 5);
                Line(22, 20, 29, 22);
                Line(20, 25, 27, 25);
                Line(7, 24, 13, 30, 4);
                Line(13, 30, 35, 30, 5);
                Line(35, 30, 41, 24, 4);
                Line(10, 26, 38, 26, 2);
                Line(33, 16, 21, 35, 2);
                Line(21, 35, 19, 38, 4);
                break;
            case ActivityIcon.Vehicle:
                Line(11, 23, 16, 15);
                Line(16, 15, 29, 15);
                Line(29, 15, 35, 23);
                Line(23, 15, 23, 23);
                Line(11, 26, 37, 26, 8);
                Dot(15, 32, 4, pen.Handle);
                Dot(33, 32, 4, pen.Handle);
                Dot(15, 32, 1.5f, badge.Handle);
                Dot(33, 32, 1.5f, badge.Handle);
                break;
        }
    }
}
