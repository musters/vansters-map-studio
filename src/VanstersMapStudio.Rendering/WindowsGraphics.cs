using System;
using System.Runtime.InteropServices;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Rendering;

// Private Windows ABI bindings. Slots are zero-based and include inherited methods
// from IUnknown and ID2D1Resource. See d2d1.h, dwrite.h and wincodec.h.
internal static unsafe class WindowsGraphics
{
    internal static readonly Guid WicFactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    internal static readonly Guid WicFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    internal static readonly Guid D2DFactory = new("06152247-6f50-465a-9245-118bfd3b6007");
    internal static readonly Guid WriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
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

    internal static void Raster(nint target, Point topLeft, Point bottomRight, MapRaster raster)
    {
        // Direct2D receives a pointer and pitch but no source length.
        if (raster.PremultipliedBgra.IsDefault || raster.Size.ByteCount != raster.PremultipliedBgra.Length)
            throw new ArgumentException("Raster pixels do not match its dimensions.", nameof(raster));
        const int createBitmap = 4, drawBitmap = 26;
        const uint linear = 1;
        var sourceSize = new SizeU((uint)raster.Size.Width, (uint)raster.Size.Height);
        var format = PixelFormat;
        var destination = new Rect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        var create = (delegate* unmanaged[Stdcall]<nint, SizeU, byte*, uint, BitmapProperties*, nint*, int>)Methods(target)[createBitmap];
        var draw = (delegate* unmanaged[Stdcall]<nint, nint, Rect*, float, uint, nint, void>)Methods(target)[drawBitmap];
        nint handle;
        int hr;
        fixed (byte* pixels = raster.PremultipliedBgra.AsSpan())
            hr = create(target, sourceSize, pixels, (uint)raster.Size.Stride, &format, &handle);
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

    internal static void Stroke(nint factory, nint target, ReadOnlySpan<Point> points, RouteStroke stroke)
    {
        const int createPath = 10, open = 17, beginFigure = 5, addLines = 6, endFigure = 8, close = 9;
        const int drawGeometry = 22;
        const uint hollow = 1, openFigure = 0;
        nint handle;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Methods(factory)[createPath])(factory, &handle);
        using var path = new Owned(hr, handle);
        hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Methods(path.Handle)[open])(path.Handle, &handle);
        using (var sink = new Owned(hr, handle))
        {
            var methods = Methods(sink.Handle);
            ((delegate* unmanaged[Stdcall]<nint, Point, uint, void>)methods[beginFigure])(sink.Handle, points[0], hollow);
            fixed (Point* rest = points[1..])
                ((delegate* unmanaged[Stdcall]<nint, Point*, uint, void>)methods[addLines])(sink.Handle, rest, (uint)points.Length - 1);
            ((delegate* unmanaged[Stdcall]<nint, uint, void>)methods[endFigure])(sink.Handle, openFigure);
            Check(((delegate* unmanaged[Stdcall]<nint, int>)methods[close])(sink.Handle));
        }
        using var brush = Brush(target, stroke.Color);
        var draw = (delegate* unmanaged[Stdcall]<nint, nint, nint, float, nint, void>)Methods(target)[drawGeometry];
        using var style = CreateStrokeStyle(factory, stroke.Cap, stroke.Join, stroke.Tip.HasValue);
        draw(target, path.Handle, brush.Handle, stroke.WidthPixels, style?.Handle ?? 0);
    }

    internal static void Text(nint factory, nint target, Point origin, FrameSize size, MapText label)
    {
        const int createTextFormat = 15, drawText = 27, setWordWrapping = 5;
        const uint normalWeight = 400, normalStyle = 0, normalStretch = 5, noWrap = 1;
        var create = (delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)Methods(factory)[createTextFormat];
        nint handle;
        int hr;
        fixed (char* family = label.FontFamily, locale = "en-US")
            hr = create(factory, family, 0, normalWeight, normalStyle, normalStretch, label.FontSizePixels, locale, &handle);
        using var format = new Owned(hr, handle);
        Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Methods(handle)[setWordWrapping])(handle, noWrap));
        using var brush = Brush(target, label.Color);
        var bounds = new Rect(origin.X, origin.Y, origin.X + size.Width, origin.Y + size.Height);
        var draw = (delegate* unmanaged[Stdcall]<nint, char*, uint, nint, Rect*, nint, uint, uint, void>)Methods(target)[drawText];
        fixed (char* text = label.Text)
            draw(target, text, (uint)label.Text.Length, format.Handle, &bounds, brush.Handle, 0, 0);
    }
}
