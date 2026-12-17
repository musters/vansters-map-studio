using System;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ProgressStrokeTests
{
    private static readonly ProjectProjection Projection = new(new(18, Hemisphere.North));
    private static readonly FrameSize Size = new(256, 64);
    private static readonly FrameCamera Camera = new(Projection.Project(new(-75, 0)), 1);

    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Gaps", "Test")
    {
        RouteSegments =
        [
            [new(-75.001, 0), new(-75.0005, 0)],
            [], [new(-75, 0)], [new(-75, 0), new(-75, 0)],
            [new(-74.9995, 0), new(-74.999, 0)]
        ]
    };

    [Theory]
    [InlineData(0, false, false, false, false)]
    [InlineData(25, true, false, false, false)]
    [InlineData(50, true, true, false, false)]
    [InlineData(75, true, true, true, false)]
    [InlineData(100, true, true, true, true)]
    public void PreviewAndPngOnlyColorTravelledPositions(int percent, bool a, bool b, bool c, bool d)
    {
        var theme = ProjectTheme.CreateDefault().Current;
        var route = new RouteGeometry(Trip()).PrepareProgress(Projection, theme);
        var scene = new FrameScene(theme.Background, route.BaseStrokes);
        var frame = new FrameState(0, route.Travelled(route.Distances.TotalMetres * percent / 100, theme));
        var renderer = new Direct2DFrameRenderer();
        var preview = PreviewBitmap.Render(renderer, scene, Camera, Size, frame);
        var pixels = new byte[Size.ByteCount];
        preview.CopyPixels(pixels, Size.Stride, 0);
        var png = new byte[Size.ByteCount];
        PngPixels.RenderStraightBgra(renderer, scene, Camera, Size, frame, png);
        Assert.Equal(pixels, PngAlphaTests.EncodeAndDecode(Size, png));

        Rgba At(int x)
        {
            int i = 32 * Size.Stride + x * FrameSize.BytesPerPixel;
            return new Rgba(pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]);
        }
        Assert.Equal(a ? theme.Progress : theme.Route, At(30));
        Assert.Equal(b ? theme.Progress : theme.Route, At(60));
        Assert.Equal(c ? theme.Progress : theme.Route, At(196));
        Assert.Equal(d ? theme.Progress : theme.Route, At(226));
        Assert.Equal(theme.Background, At(128));
        if (percent == 0) Assert.Empty(frame.Foreground);
        if (percent == 100)
        {
            Assert.Equal(2, frame.Foreground.Length);
            Assert.All(frame.Foreground, item => Assert.Null(Assert.IsType<RouteStroke>(item).Tip));
        }
    }

    [Theory]
    [InlineData(StrokeCap.Flat)]
    [InlineData(StrokeCap.Round)]
    [InlineData(StrokeCap.Square)]
    public void MovingTipUsesTheInterpolatedEndpointWithoutCapOvershoot(StrokeCap cap)
    {
        var theme = ProjectTheme.CreateDefault().Current with { RouteCap = cap };
        var route = new RouteGeometry(Trip()).PrepareProgress(Projection, theme);
        var gap = route.Distances.CumulativeMetres[0][1];
        var metres = gap / 2;
        var partial = route.Travelled(metres, theme);
        var active = Assert.IsType<RouteStroke>(Assert.Single(partial));
        Assert.Equal(route.Distances.PositionAt(metres)!.Value.Project(Projection), active.Tip!.Value.Position);
        var pixels = new byte[Size.ByteCount];
        new Direct2DFrameRenderer().Render(new FrameScene(theme.Background, route.BaseStrokes),
            Camera, Size, new(0, partial), pixels);
        Assert.Equal(theme.Progress.R, pixels[32 * Size.Stride + 42 * 4 + 2]);
        Assert.Equal(theme.Route.R, pixels[32 * Size.Stride + 46 * 4 + 2]);
        Assert.Null(Assert.IsType<RouteStroke>(Assert.Single(route.Travelled(gap, theme))).Tip);
        var next = route.Travelled(Math.BitIncrement(gap), theme);
        Assert.Equal(2, next.Length);
        Assert.Equal(route.Distances.PositionAt(Math.BitIncrement(gap))!.Value.Project(Projection),
            Assert.IsType<RouteStroke>(next[1]).Tip!.Value.Position);
        Assert.Empty(route.Travelled(-1, theme));
        Assert.Equal(2, route.Travelled(double.MaxValue, theme).Length);
        Assert.Throws<OperationCanceledException>(() => route.Travelled(metres, theme, new CancellationToken(true)));
    }
}
