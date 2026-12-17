using System;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MarkerOrientationTests
{
    private static readonly MapTheme Theme = ProjectTheme.CreateDefault().Current;

    private static RouteProgress Prepare(AdventureProject trip) =>
        new RouteGeometry(trip).PrepareProgress(new ProjectProjection(new(18, Hemisphere.North)), Theme);

    private static ActivityMarker At(RouteProgress route, double distance, bool enabled = true) =>
        Assert.IsType<ActivityMarker>(route.WithActivityMarker(distance, Theme with { OrientMarker = enabled })[^1]);

    [Fact]
    public void SmoothTurnSkipsStationarySamplesAndDoesNotBlendAcrossGaps()
    {
        var route = Prepare(new AdventureProject("Trip", AdventureActivity.Hiking, "Corner", "Test")
        {
            RouteSegments =
            [
                [new(-75.001, 0), new(-75.001, 0), new(-75, 0), new(-75, 0), new(-75, 0.001), new(-75, 0.001)],
                [new(-75, 0.01), new(-75, 0.01), new(-75, 0.009)]
            ]
        });
        var first = route.Distances.CumulativeMetres[0];
        double turn = first[2], gap = first[^1];
        Assert.False(Theme.OrientMarker);
        Assert.Equal(0, At(route, 0).RotationRadians, 6);
        Assert.Equal(-Math.PI / 4, At(route, turn).RotationRadians, 6);
        Assert.Equal(-Math.PI / 2, At(route, gap).RotationRadians, 6);
        Assert.Equal(Math.PI / 2, At(route, Math.BitIncrement(gap)).RotationRadians, 6);
        Assert.Equal(Math.PI / 2, At(route, route.Distances.TotalMetres).RotationRadians, 6);
        double previous = 0;
        for (int offset = -10; offset <= 10; offset++)
        {
            var marker = At(route, turn + offset);
            var upright = At(route, turn + offset, false);
            Assert.Equal(upright.Position, marker.Position);
            Assert.Equal(0, upright.RotationRadians);
            Assert.InRange(previous - marker.RotationRadians, 0, 0.12);
            previous = marker.RotationRadians;
        }
        Assert.Equal(-Math.PI / 4, At(route, turn).RotationRadians, 6);
    }

    [Fact]
    public void WestwardTurnTakesShortArcAcrossAngleBoundary()
    {
        var route = Prepare(new AdventureProject("Trip", AdventureActivity.Canoeing, "West", "Test")
        {
            RouteSegments = [[new(-74.999, 0.0001), new(-75, 0), new(-75.001, 0.0001)]]
        });
        double turn = route.Distances.CumulativeMetres[0][1];
        for (int offset = -10; offset <= 10; offset++)
            Assert.InRange(Math.Cos(At(route, turn + offset).RotationRadians), -1, -0.99);
    }

    [Fact]
    public void NativeRotationMovesHikerHeadAroundFixedBadgeCentre()
    {
        var size = new FrameSize(64, 64);
        var center = new MapPoint(500000, 0);
        byte[] Render(double angle)
        {
            var pixels = new byte[size.ByteCount];
            var marker = new ActivityMarker(center, ActivityIcon.Hiking, 48, Theme.Activity) { RotationRadians = angle };
            new Direct2DFrameRenderer().Render(new FrameScene(Theme.Background, []), new(center, 1), size,
                new(0, [marker]), pixels);
            return pixels;
        }

        byte Red(byte[] pixels, int x, int y) => pixels[y * size.Stride + x * FrameSize.BytesPerPixel + 2];
        var upright = Render(0);
        var rotated = Render(-Math.PI / 2);
        Assert.True(Red(upright, 34, 18) < 50);
        Assert.Equal(Theme.Activity.R, Red(rotated, 34, 18));
        Assert.True(Red(rotated, 18, 30) < 50);
        Assert.Equal(Theme.Activity.R, Red(upright, 18, 30));
        Assert.Throws<ArgumentException>(() => Render(double.NaN));
    }
}
