using System;
using System.Collections.Generic;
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
    FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
        Span<byte> destination, CancellationToken cancellationToken = default);

    TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default);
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

// Preserve the source requirements separately from the frame’s draw items.
public sealed record MinimapPanel(MinimapLayout Layout, PixelBounds Content, SourceCredits Sources,
    SafeMargins Margins, ThemeFont Font)
{
    // A visit uses a landmark symbol, never the intro's custom activity icon.
    public AttributionBlock? RequiredCredit(LayerSettings display) => Sources.ForFrame(display, false, Margins, Font);
}

public sealed record FrameScene(Rgba Background, ImmutableArray<DrawItem> Layers)
{
    public MinimapPanel? Panel { get; init; }
    public LayerOrder Order { get; init; } = LayerOrder.Default;
    // Standalone scenes draw all supplied items. Projects start with their reference route hidden.
    public LayerSettings Display { get; init; } = AllVisible;
    private static LayerSettings AllVisible { get; } = new() { ReferenceRoute = LayerDisplay.Full };

    public IEnumerable<DrawItem> InDrawOrder(FrameState state, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(Order);
        token.ThrowIfCancellationRequested();
        if (Layers.IsDefault || state.Foreground.IsDefault)
            throw new ArgumentException("Initialize both layer collections.");
        return Order.Compose(Layers, state.Foreground, Display, token);
    }
}

public sealed record FrameState(int FrameIndex, ImmutableArray<DrawItem> Foreground);

public abstract record DrawItem
{
    protected DrawItem(MapLayer layer) => Layer = layer;

    public MapLayer Layer
    {
        get;
        init => field = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<StrokeCap>))]
public enum StrokeCap { Flat, Square, Round }

[JsonConverter(typeof(JsonStringEnumConverter<StrokeJoin>))]
public enum StrokeJoin { Miter, Bevel, Round }

public sealed record RouteStroke(ImmutableArray<MapPoint> Points, Rgba Color, float WidthPixels,
    StrokeCap Cap = StrokeCap.Flat, StrokeJoin Join = StrokeJoin.Miter) : DrawItem(MapLayer.RecordedRoute)
{
    // Draw through the indexed vertex, then only as far as the interpolated tip.
    public StrokeTip? Tip { get; init; }
}

public readonly record struct StrokeTip(int StartIndex, MapPoint Position);

public sealed record IconImage(FrameSize Size, ImmutableArray<byte> PremultipliedBgra);

public sealed record ActivityMarker(MapPoint Position, ActivityIcon Icon, float SizePixels, Rgba Color)
    : DrawItem(MapLayer.Markers)
{
    public IconImage? Image { get; init; }
    // Clockwise in screen coordinates, with the original artwork facing right.
    public double RotationRadians { get; init; }
}

public sealed record MapText(MapPoint TopLeft, string Text, ThemeFont Font, Rgba Color) : DrawItem(MapLayer.Labels)
{
    public int HaloPixels { get; init; }
    public float? AutoPlacementGap { get; init; }
    public float Opacity
    {
        get;
        init => field = value is >= 0 and <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(Opacity));
    } = 1;

    public MapText(MapPoint topLeft, string text, string family, float sizePixels, Rgba color)
        : this(topLeft, text, new ThemeFont(family, sizePixels), color) { }
}

// Both corners are outer pixel edges. Source bytes have the same layout as the output.
public sealed record MapRaster(MapPoint TopLeft, MapPoint BottomRight, FrameSize Size,
    ImmutableArray<byte> PremultipliedBgra) : DrawItem(MapLayer.Terrain);
