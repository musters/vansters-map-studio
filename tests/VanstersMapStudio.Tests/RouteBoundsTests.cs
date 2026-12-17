using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class RouteBoundsTests
{
    private static RouteGeometry Route(ImmutableArray<ImmutableArray<Wgs84Point>> segments, ProjectGrid? grid = null) =>
        new(new AdventureProject("Bounds", AdventureActivity.Hiking, "Trip", "Ontario", grid: grid)
        {
            RouteSegments = segments
        });

    [Theory]
    [InlineData(960, 720)]
    [InlineData(3840, 2160)]
    [InlineData(301, 701)]
    public void FitIncludesEverySelectedPointWithPhysicalPixelPadding(int width, int height)
    {
        Wgs84Point a = new(-75, 46), bend = new(-74.9, 46.05), b = new(-75.01, 46);
        Wgs84Point isolated = new(-75.1, 46), landmark = new(-75, 45.99);
        var route = Route([[a, bend, b], [], [isolated]]);
        var bounds = Assert.IsType<RouteBounds>(route.GetBounds(landmarks: [landmark]));
        Assert.Equal(new ProjectGrid(18, Hemisphere.North), bounds.Projection.Grid);
        var size = new FrameSize(width, height);
        const double padding = 20;
        var camera = bounds.Fit(size, padding);
        var transform = new FrameTransform(camera, size);
        const double epsilon = 0.000001;
        double closest = double.PositiveInfinity;
        foreach (var point in new[] { a, bend, b, isolated, landmark })
        {
            var pixel = transform.WorldToScreen(bounds.Projection.Project(point));
            double inset = Math.Min(Math.Min(pixel.X, width - pixel.X), Math.Min(pixel.Y, height - pixel.Y));
            Assert.True(inset >= padding - epsilon);
            closest = Math.Min(closest, inset);
        }
        Assert.Equal(padding, closest, 6);
        Assert.True(route.GetBounds()!.SouthWest.Northing > bounds.SouthWest.Northing);
    }

    [Fact]
    public void SavedGridAndSelectionControlWhichLocationsAreProjected()
    {
        var grid = new ProjectGrid(17, Hemisphere.North);
        var route = Route([[new(-78, 46)]], grid);
        Assert.Equal(grid, route.GetBounds()!.Projection.Grid);
        Assert.Null(route.GetBounds(routeVisible: false));
        Assert.Null(Route([[], []]).GetBounds());
        Assert.Null(Route([], grid).GetBounds());
        Assert.Throws<ArgumentOutOfRangeException>(() => route.GetBounds(landmarks: [new(-75, 46)]));
        var selected = Route([[new(-75, 46)]]).GetBounds(routeVisible: false, landmarks: [new(-81, 47)])!;
        Assert.Equal(grid, selected.Projection.Grid);
        Assert.Equal(selected.SouthWest, selected.NorthEast);
        Assert.Throws<ArgumentException>(() => Route([[new(-75, 46)]]).GetBounds(landmarks: [new(-81, 47)]));
    }

    [Fact]
    public void RepeatedPointAndSingleAxisExtentsKeepAFiniteCenteredView()
    {
        var size = new FrameSize(200, 100);
        var point = new Wgs84Point(-75, 46);
        var repeated = Route([[point, point], [point]]).GetBounds()!;
        var camera = repeated.Fit(size);
        Assert.Equal(repeated.SouthWest, camera.Center);
        Assert.Equal(100d / 90, camera.MetresPerPixel, 10);
        var vertical = Route([[point, new(-75, 47)]]).GetBounds()!;
        var pixels = new FrameTransform(vertical.Fit(size), size);
        Assert.Equal(100, pixels.WorldToScreen(vertical.SouthWest).X, 6);
        Assert.Equal(95, pixels.WorldToScreen(vertical.SouthWest).Y, 6);
        Assert.Equal(5, pixels.WorldToScreen(vertical.NorthEast).Y, 6);
    }

    [Fact]
    public void NearCoincidentLocationsRemainInsidePaddingAfterCenterRounding()
    {
        var bounds = Route([[new(-75, 46), new(-75, Math.BitIncrement(46d))]]).GetBounds()!;
        var size = new FrameSize(200, 100);
        var transform = new FrameTransform(bounds.Fit(size, 10), size);
        Assert.InRange(transform.WorldToScreen(bounds.SouthWest).Y, 10, 90);
        Assert.InRange(transform.WorldToScreen(bounds.NorthEast).Y, 10, 90);
    }

    [Fact]
    public void FittedHorizontalStrokeRendersInsideTheRequestedMargin()
    {
        var route = Route([[new(-75.001, 0), new(-74.999, 0)]]);
        var bounds = route.GetBounds()!;
        var size = new FrameSize(256, 64);
        var strokes = route.CreateStrokes(bounds.Projection, new Rgba(210, 60, 20), 4);
        var frame = new byte[size.ByteCount];
        new Direct2DFrameRenderer().Render(new FrameScene(default, [.. strokes]), bounds.Fit(size, 16),
            size, new FrameState(0, []), frame);
        byte Alpha(int x) => frame[32 * size.Stride + x * FrameSize.BytesPerPixel + 3];
        Assert.Equal(0, Alpha(8));
        Assert.Equal(255, Alpha(17));
        Assert.Equal(255, Alpha(238));
        Assert.Equal(0, Alpha(248));
    }

    [Fact]
    public void RejectsInvalidGeometryUnusableFramesAndCancellation()
    {
        var route = Route([[new(-75, 46)]]);
        var bounds = route.GetBounds()!;
        Assert.Throws<ArgumentOutOfRangeException>(() => bounds.Fit(new(0, 100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => bounds.Fit(new(100, 10), 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => bounds.Fit(new(100, 100), double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => bounds.Fit(new(100, 100), -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => route.GetBounds(landmarks: [new(double.NaN, 46)]));
        Assert.Throws<OperationCanceledException>(() => route.GetBounds(token: new CancellationToken(true)));
    }
}
