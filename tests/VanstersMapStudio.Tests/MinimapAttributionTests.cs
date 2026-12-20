using System;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MinimapAttributionTests
{
    private static Guid Attach(AdventureProject project, AssetKind kind, string text, string file)
    {
        var source = CommercialUseTests.Sample() with { Attribution = text };
        project.Sources.Register(source);
        var id = Guid.NewGuid();
        project.RegisterAsset(new(id, kind, source.Id, "Assets/" + file, 10, CommercialUseTests.Digest));
        return id;
    }

    internal static void AttachMap(AdventureProject project, string text)
    {
        var id = Attach(project, AssetKind.Map, text, "map.png");
        project.AttachBaseMap(new(id, new(32618, 499000, 5095000, 501000, 5093000), 1, 1),
            new(18, Hemisphere.North));
    }

    private static EvaluatedFrame Frame(string? terrain = "Map © A", string reference = "Trail © B",
        bool visible = true, int padding = 100)
    {
        var trip = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46), new(-74.996, 46)]]
        };
        if (terrain != null) AttachMap(trip, terrain);
        trip.AttachReference(Attach(trip, AssetKind.Gpx, reference, "reference.gpx"), null);
        if (visible) trip.ShowReference(trip.ReferenceTerms!);
        trip.SelectIcon(Attach(trip, AssetKind.Icon, "Unused custom icon", "icon.png"));
        trip.SetLayers(trip.Layers with { Labels = new(false, 100) });
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, trip.Theme.Current, trip.Layers)
            .WithBaseMap(new(new(499000, 5095000), new(501000, 5093000), new(1, 1), [20, 30, 40, 255]))
            .WithReference([[new(499900, 5094000), new(500100, 5094000)]]);
        var visit = map.LandmarkRoute(trip).AtDistance(0)[0].Occurrence;
        var item = new Minimap(Guid.NewGuid(), "Lake", 960, 720, null, visit)
        {
            Layout = MinimapLayout.Default with { Padding = padding, Labels = MinimapLabels.None, OpacityPercent = 0 }
        };
        var snapshot = new MinimapSnapshot(trip, item, map, bounds);
        trip.SetLayers(trip.Layers with { Terrain = new(false, 100), ReferenceRoute = new(false, 100) });
        return snapshot.EvaluatePreview(item.Name, item.Size);
    }

    [Theory]
    [InlineData("Trail © B", true, "Map © A\nTrail © B")]
    [InlineData("Map © A", true, "Map © A")]
    [InlineData("Trail © B", false, "Map © A")]
    public void TransparentMinimapKeepsOnlyVisibleCreditsInsidePadding(string path, bool visible, string expected)
    {
        var frame = Frame(reference: path, visible: visible);
        var block = Assert.Single(frame.State.Foreground.OfType<AttributionBlock>());
        Assert.Equal(expected, block.Text);
        var pixels = new byte[frame.Size.ByteCount];
        var fonts = PngPixels.RenderStraightBgra(new Direct2DFrameRenderer(), frame.Scene, frame.Camera,
            frame.Size, frame.State, pixels);
        var credit = Assert.Single(fonts.Labels);
        Assert.True(credit.IsAttribution);
        var ink = credit.InkBounds!.Value;
        Assert.True(new PixelBounds(100, 100, 860, 620).Contains(ink));
        var decoded = PngAlphaTests.EncodeAndDecode(frame.Size, pixels);
        Assert.Equal(0, decoded[3]);
        bool white = false, black = false;
        for (int y = (int)ink.Top; y < ink.Bottom; y++)
            for (int x = (int)ink.Left; x < ink.Right; x++)
            {
                int offset = y * frame.Size.Stride + x * FrameSize.BytesPerPixel;
                if (decoded[offset + 3] != 255) continue;
                white |= decoded[offset] == 255;
                black |= decoded[offset] == 0;
            }
        Assert.True(white && black);
    }

    [Fact]
    public void MissingChangedOrDuplicateNoticesFailBeforeRendering()
    {
        var frame = Frame();
        var block = Assert.Single(frame.State.Foreground.OfType<AttributionBlock>());
        var items = frame.State.Foreground.Remove(block);
        var pixels = new byte[frame.Size.ByteCount];
        void Render(FrameState state) => PngPixels.RenderStraightBgra(new Direct2DFrameRenderer(),
            frame.Scene, frame.Camera, frame.Size, state, pixels);
        Assert.Throws<AttributionException>(() => Render(new(0, items)));
        Assert.Throws<AttributionException>(() => Render(new(0, items.Add(block with { Text = "Map © A" }))));
        Assert.Throws<AttributionException>(() => Render(new(0, frame.State.Foreground.Add(block))));
        Assert.Throws<AttributionException>(() => Render(new(0, items.Add(block with { Layer = MapLayer.Labels }))));
        Assert.True(pixels.AsSpan().IndexOfAnyExcept((byte)0) < 0);
    }

    [Theory]
    [InlineData(570, true)]
    [InlineData(200, false)]
    public void PngValidationChecksVisitTextAgainstRenderedCreditBounds(int top, bool overlaps)
    {
        var frame = Frame();
        var scene = frame.Scene with { Display = frame.Scene.Display with { Labels = LayerDisplay.Full } };
        var point = new FrameTransform(frame.Camera, frame.Size).ScreenToWorld(new(110, top));
        var label = new MapText(point, "Lake", scene.Panel!.Font, new(100, 100, 100));
        var state = new FrameState(0, frame.State.Foreground.Add(label));
        void Render() => PngPixels.RenderStraightBgra(new Direct2DFrameRenderer(), scene, frame.Camera,
            frame.Size, state, new byte[frame.Size.ByteCount]);
        if (overlaps) Assert.Contains("overlaps", Assert.Throws<AttributionException>(Render).Message);
        else Render();
    }

    private sealed class SilentRenderer : IFrameRenderer
    {
        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            throw new NotSupportedException();
        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default) => new([]);
    }

    [Fact]
    public void MissingSourceMissingInkAndUnfitCreditsAreRejectedButExplicitNoneIsAllowed()
    {
        static void Render(EvaluatedFrame frame, IFrameRenderer? renderer = null, CancellationToken token = default) =>
            PngPixels.RenderStraightBgra(renderer ?? new Direct2DFrameRenderer(), frame.Scene, frame.Camera,
                frame.Size, frame.State, new byte[frame.Size.ByteCount], token);
        Assert.Throws<AttributionException>(() => Render(Frame(null)));
        Assert.Throws<AttributionException>(() => Render(Frame(), new SilentRenderer()));
        Assert.Throws<AttributionException>(() => Render(Frame(padding: 340)));
        Assert.Throws<OperationCanceledException>(() => Render(Frame(), token: new(true)));
        Render(Frame("None", " none "));
    }
}
