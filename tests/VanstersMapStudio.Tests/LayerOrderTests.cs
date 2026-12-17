using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class LayerOrderTests
{
    private static readonly ImmutableArray<MapLayer> Expected =
    [
        MapLayer.Background, MapLayer.Terrain, MapLayer.Water, MapLayer.Roads, MapLayer.ReferenceRoute,
        MapLayer.RecordedRoute, MapLayer.Markers, MapLayer.Labels, MapLayer.Attribution
    ];

    private static RouteStroke Band(MapLayer layer, byte red, int width) =>
        new([new(-50, 0), new(50, 0)], new Rgba(red, 70, 80), width) { Layer = layer };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverlappingLayersMatchInPreviewAndDecodedPng(bool changeOrder)
    {
        // Nested opaque bands expose every layer. Split the reversed input across
        // scene and frame to force dynamic content underneath static labels.
        var still = ImmutableArray.CreateBuilder<DrawItem>();
        var animated = ImmutableArray.CreateBuilder<DrawItem>();
        for (int i = Expected.Length - 1; i >= 0; i--)
        {
            var band = Band(Expected[i], (byte)(20 + i), (Expected.Length - i) * 10);
            (i % 2 == 0 ? still : animated).Add(band);
        }
        var scene = new FrameScene(new Rgba(1, 2, 3), still.ToImmutable());
        if (changeOrder)
            scene = scene with { Order = new LayerOrder(Expected.SetItem(2, MapLayer.Roads).SetItem(3, MapLayer.Water)) };
        var state = new FrameState(12, animated.ToImmutable());
        var camera = new FrameCamera(new(0, 0), 1);
        var size = new FrameSize(120, 100);
        var renderer = new Direct2DFrameRenderer();
        var preview = PreviewBitmap.Render(renderer, scene, camera, size, state);
        byte[] displayed = new byte[size.ByteCount];
        preview.CopyPixels(displayed, size.Stride, 0);
        byte[] export = new byte[size.ByteCount];
        PngPixels.RenderStraightBgra(renderer, scene, camera, size, state, export);
        byte[] decoded = PngAlphaTests.EncodeAndDecode(size, export);
        Assert.Equal(displayed, decoded);
        for (int i = 0; i < Expected.Length; i++)
        {
            int row = 50 + (Expected.Length - i) * 5 - 3;
            int winner = changeOrder && i == 3 ? 2 : i;
            Assert.Equal(20 + winner, decoded[row * size.Stride + 60 * FrameSize.BytesPerPixel + 2]);
        }
    }

    [Fact]
    public void StableLayerOrderKeepsProgressOverRouteAndUnderLabels()
    {
        var route = new RouteStroke([new(0, 0), new(1, 1)], default, 2);
        var label = new MapText(default, "Route", "Segoe UI", 12, default);
        var terrain = new MapRaster(new(0, 1), new(1, 0), new(1, 1), [0, 0, 0, 255]);
        var progress = route with { WidthPixels = 3 };
        var second = route with { WidthPixels = 4 };
        var scene = new FrameScene(default, [label, route, second, terrain]);
        var state = new FrameState(1, [progress]);
        Assert.Equal(new DrawItem[] { terrain, route, second, progress, label }, scene.InDrawOrder(state));
        Assert.Equal(new DrawItem[] { label, route, second, terrain }, scene.Layers.ToArray());
        Assert.Throws<OperationCanceledException>(() => scene.InDrawOrder(state, new CancellationToken(true)).ToArray());
    }

    [Fact]
    public void RejectsIncompleteRepeatedUnknownAndObscuredAttributionLayers()
    {
        Assert.Throws<ArgumentException>(() => new LayerOrder(Expected.RemoveAt(1)));
        Assert.Throws<ArgumentException>(() => new LayerOrder(Expected.SetItem(1, MapLayer.Water)));
        Assert.Throws<ArgumentException>(() => new LayerOrder(Expected.SetItem(3, (MapLayer)99)));
        Assert.Throws<ArgumentException>(() => new LayerOrder(Expected.SetItem(7, MapLayer.Attribution).SetItem(8, MapLayer.Labels)));
        Assert.Throws<ArgumentException>(() => new LayerOrder(Expected.SetItem(0, MapLayer.Terrain).SetItem(1, MapLayer.Background)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Band((MapLayer)99, 0, 1));
    }
}
