using System;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class AttributionTests
{
    private readonly Direct2DFrameRenderer _renderer = new();
    private readonly AdventureProject _trip = new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.003, 45), new(-75, 45.001), new(-74.997, 45)]]
    };

    [Fact]
    public void OnlyVisibleSourcesContributeAndIdenticalCreditsAppearOnce()
    {
        var credits = new SourceCredits("Map © A", "Path © B", "Icon © C");
        var display = LayerSettings.Default with { Labels = new(false, 100), Terrain = new(true, 0) };
        string? Text(SourceCredits source, bool custom = true) =>
            source.ForFrame(display, custom, _trip.Margins, _trip.Theme.Current.LabelFont)?.Text;
        Assert.Equal("Map © A\nIcon © C", Text(credits));
        Assert.Equal("Map © A", Text(credits, false));
        display = display with { Terrain = new(false, 100), ReferenceRoute = LayerDisplay.Full };
        Assert.Equal("Path © B\nIcon © C", Text(credits));
        Assert.Equal("Path © B", Text(credits with { Icon = credits.Reference }));
        display = display with { Markers = new(false, 100) };
        Assert.Null(Text(credits with { Reference = " none " }));
    }

    [Theory]
    [InlineData(IntroResolution.HD)]
    [InlineData(IntroResolution.UHD)]
    public void IntroOutputKeepsCreditsInsideSafeAreaThroughoutTravel(IntroResolution resolution)
    {
        var preset = new ExportPreset(resolution, 30, 1, 960, 720, ExportPreset.Default.Control);
        _trip.SetOutput(15, preset, null, TravelEasing.EaseInOut);
        var route = new RouteGeometry(_trip);
        var bounds = route.GetBounds()!;
        var theme = _trip.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, _trip.Layers)
            .WithCredits(new("Map © A", "Path © B", null))
            .WithStyle(theme with { RouteWidthPixels = 11 }, _trip.Layers with { ReferenceRoute = LayerDisplay.Full });
        var layout = MapLabelLayout.Prepare(_trip.Labels, theme, bounds.Projection, _renderer);
        var snapshot = new IntroSnapshot(_trip.Output, map, bounds, layout, _trip.Margins);
        var size = snapshot.OutputSize;
        var pixels = new byte[size.ByteCount];
        PixelBounds? first = null;
        foreach (int index in new[] { 0, 225, _trip.Intro.LastFrameIndex })
        {
            var frame = snapshot.Evaluate(index);
            var block = Assert.IsType<AttributionBlock>(frame.Scene.InDrawOrder(frame.State).Last());
            Assert.Equal("Map © A\nPath © B", block.Text);
            var fonts = snapshot.RenderOutput(_renderer, index, pixels);
            var credit = fonts.Labels.Last();
            Assert.True(credit.IsAttribution);
            Assert.True(_trip.Margins.Title(size).Contains(credit.InkBounds!.Value));
            first ??= credit.InkBounds;
            Assert.Equal(first, credit.InkBounds);
            Assert.True(HasInk(size, pixels, first.Value, 255));
            Assert.True(HasInk(size, pixels, first.Value, 0));
        }
    }

    private static bool HasInk(FrameSize size, byte[] pixels, PixelBounds box, byte color)
    {
        for (int y = (int)box.Top; y < box.Bottom; y++)
            for (int x = (int)box.Left; x < box.Right; x++)
            {
                int i = y * size.Stride + x * 4;
                if (pixels[i] == color && pixels[i + 1] == color && pixels[i + 2] == color && pixels[i + 3] == 255)
                    return true;
            }
        return false;
    }

    [Theory]
    [InlineData(960, 720)]
    [InlineData(321, 181)]
    public void TransparentPngWrapsWithoutLosingCreditsWhenLabelsAreHidden(int width, int height)
    {
        var size = new FrameSize(width, height);
        var scene = new FrameScene(default, []) { Display = _trip.Layers with { Labels = new(false, 100) } };
        var block = new AttributionBlock("Map © Example cartography and waterways contributors, 2026",
            new SafeMargins(12.5, 5), _trip.Theme.Current.LabelFont);
        var state = new FrameState(0, [block]);
        var pixels = new byte[size.ByteCount];
        var fonts = PngPixels.RenderStraightBgra(_renderer, scene, new(default, 1), size, state, pixels);
        var credit = Assert.Single(fonts.Labels);
        if (width == 321) Assert.True(credit.HeightPixels > 2 * credit.Requested.SizePixels);
        var box = credit.InkBounds!.Value;
        Assert.True(block.Margins.Title(size).Contains(box));
        var decoded = PngAlphaTests.EncodeAndDecode(size, pixels);
        Assert.Equal(0, decoded[3]);
        Assert.True(HasInk(size, decoded, box, 255));
        Assert.True(HasInk(size, decoded, box, 0));
    }

    [Fact]
    public void UnrenderableCreditCannotPublishPartialPixels()
    {
        var size = new FrameSize(320, 180);
        var pixels = new byte[size.ByteCount];
        var scene = new FrameScene(new(255, 255, 255), []);
        var block = new AttributionBlock("Map © A", new(49, 5), _trip.Theme.Current.LabelFont);
        void Render(AttributionBlock item, CancellationToken token = default) =>
            _renderer.Render(scene, new(default, 1), size, new(0, [item]), pixels, token);
        Assert.Throws<AttributionException>(() => Render(block));
        Assert.Throws<AttributionException>(() => Render(block with { Margins = _trip.Margins, Text = "\U0010FFFF" }));
        Assert.Throws<AttributionException>(() => Render(block with { Margins = _trip.Margins,
            Font = new ThemeFont("Unavailable test font", 16) { Fallbacks = [] } }));
        Assert.Throws<OperationCanceledException>(() => Render(block, new(true)));
        Assert.True(pixels.AsSpan().IndexOfAnyExcept((byte)0) < 0);
    }
}
