using System;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

// A render request is an evaluated snapshot. The renderer never advances the timeline.
public interface IFrameRenderer
{
    // The caller owns this tightly packed, top-down, premultiplied sRGB BGRA8 output.
    // Only consume the buffer after a successful return.
    void Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
        Span<byte> destination, CancellationToken cancellationToken = default);
}

public readonly record struct FrameSize(int Width, int Height)
{
    public const int BytesPerPixel = 4;

    public int Stride
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Width);
            return checked(Width * BytesPerPixel);
        }
    }

    public int ByteCount
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Height);
            return checked(Stride * Height);
        }
    }
}

public readonly record struct FrameCamera(MapPoint Center, double MetresPerPixel);
// Straight sRGB components and linear coverage, each in the range 0–255.
[method: JsonConstructor]
public readonly record struct Rgba(
    [property: JsonRequired] byte R,
    [property: JsonRequired] byte G,
    [property: JsonRequired] byte B,
    byte A = 255);

public sealed record FrameScene(Rgba Background, ImmutableArray<DrawItem> Layers);
public sealed record FrameState(int FrameIndex, ImmutableArray<DrawItem> Foreground);

public abstract record DrawItem;

public sealed record RouteStroke(ImmutableArray<MapPoint> Points, Rgba Color, float WidthPixels) : DrawItem;

public sealed record MapText(MapPoint TopLeft, string Text, string FontFamily,
    float FontSizePixels, Rgba Color) : DrawItem;

// Both corners are outer pixel edges. Source bytes have the same layout as the output.
public sealed record MapRaster(MapPoint TopLeft, MapPoint BottomRight, FrameSize Size,
    ImmutableArray<byte> PremultipliedBgra) : DrawItem;
