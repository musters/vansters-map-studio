using System;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core.Rendering;

public readonly record struct LayerDisplay
{
    public static LayerDisplay Full => new(true, 100);
    public bool Visible { get; }
    public int OpacityPercent { get; }

    // Only an explicit visibility change can exclude an optional source from review.
    [JsonIgnore] public bool Draw => Visible && OpacityPercent > 0;

    [JsonConstructor]
    public LayerDisplay(bool visible, int opacityPercent)
    {
        if (opacityPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(opacityPercent));
        Visible = visible;
        OpacityPercent = opacityPercent;
    }
}

public sealed record LayerSettings
{
    public static LayerSettings Default { get; } = new();
    public LayerDisplay Background { get; init; } = LayerDisplay.Full;
    public LayerDisplay Terrain { get; init; } = LayerDisplay.Full;
    public LayerDisplay Water { get; init; } = LayerDisplay.Full;
    public LayerDisplay Roads { get; init; } = LayerDisplay.Full;
    public LayerDisplay ReferenceRoute { get; init; } = new(false, 100);
    public LayerDisplay RecordedRoute { get; init; } = LayerDisplay.Full;
    public LayerDisplay Markers { get; init; } = LayerDisplay.Full;
    public LayerDisplay Labels { get; init; } = LayerDisplay.Full;

    public LayerDisplay this[MapLayer layer] => layer switch
    {
        MapLayer.Background => Background,
        MapLayer.Terrain => Terrain,
        MapLayer.Water => Water,
        MapLayer.Roads => Roads,
        MapLayer.ReferenceRoute => ReferenceRoute,
        MapLayer.RecordedRoute => RecordedRoute,
        MapLayer.Markers => Markers,
        MapLayer.Labels => Labels,
        MapLayer.Attribution => LayerDisplay.Full,
        _ => throw new ArgumentOutOfRangeException(nameof(layer))
    };
}
