using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;

namespace VanstersMapStudio.Core.Rendering;

public enum MapLayer
{
    Background, Terrain, Water, Roads, ReferenceRoute, RecordedRoute, Markers, Labels, Attribution
}

// A scene owns one immutable, back-to-front order for all of its frames.
public sealed class LayerOrder
{
    public static LayerOrder Default { get; } = new([
        MapLayer.Background, MapLayer.Terrain, MapLayer.Water, MapLayer.Roads,
        MapLayer.ReferenceRoute, MapLayer.RecordedRoute, MapLayer.Markers, MapLayer.Labels,
        MapLayer.Attribution]);

    public ImmutableArray<MapLayer> Layers { get; }

    public LayerOrder(ImmutableArray<MapLayer> layers)
    {
        if (layers.IsDefault || layers.Length != Enum.GetValues<MapLayer>().Length)
            throw new ArgumentException("Include every map layer exactly once.", nameof(layers));
        var seen = new HashSet<MapLayer>();
        foreach (var layer in layers)
            if (!Enum.IsDefined(layer) || !seen.Add(layer))
                throw new ArgumentException("Unknown or repeated map layer.", nameof(layers));
        if (layers[0] != MapLayer.Background || layers[^1] != MapLayer.Attribution)
            throw new ArgumentException("Keep the background first and attribution last.", nameof(layers));
        Layers = layers;
    }

    // A fixed number of passes avoids sorting or copying the scene per frame.
    // Preserve insertion order, placing progress above its base stroke within a layer.
    internal IEnumerable<DrawItem> Compose(ImmutableArray<DrawItem> scene, ImmutableArray<DrawItem> frame,
        LayerSettings display, CancellationToken token)
    {
        foreach (var layer in Layers)
        {
            token.ThrowIfCancellationRequested();
            if (!display[layer].Draw) continue;
            foreach (var item in scene)
            {
                token.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(item);
                if (item.Layer == layer) yield return item;
            }
            foreach (var item in frame)
            {
                token.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(item);
                if (item.Layer == layer) yield return item;
            }
        }
    }
}
