using System;
using System.Linq;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ActivityMarkerTests
{
    [Theory]
    [InlineData(AdventureActivity.Hiking, ActivityIcon.Hiking)]
    [InlineData(AdventureActivity.Canoeing, ActivityIcon.Canoe)]
    [InlineData(AdventureActivity.RoadTrip, ActivityIcon.Vehicle)]
    public void MarkerSharesEndpointAcrossGapsAndAtBothEnds(AdventureActivity activity, ActivityIcon icon)
    {
        var trip = new AdventureProject("Trip", activity, "Across gaps", "Test")
        {
            RouteSegments = [[new(-75, 0), new(-75.01, 0)], [], [new(-75.02, 0), new(-75.03, 0)]]
        };
        var theme = trip.Theme.Current;
        var projection = new ProjectProjection(new(18, Hemisphere.North));
        var route = new RouteGeometry(trip).PrepareProgress(projection, theme);
        double gap = route.Distances.CumulativeMetres[0][1];
        foreach (double metres in new[] { 0, gap / 2, gap, Math.BitIncrement(gap), route.Distances.TotalMetres })
        {
            var items = route.WithActivityMarker(metres, theme);
            var marker = Assert.IsType<ActivityMarker>(items[^1]);
            Assert.Equal(MapLayer.Markers, marker.Layer);
            Assert.Equal(icon, marker.Icon);
            Assert.Equal(theme.Activity, marker.Color);
            Assert.Equal(theme.ActivitySizePixels, marker.SizePixels);
            Assert.Equal(route.Distances.PositionAt(metres)!.Value.Project(projection), marker.Position);
            if (metres == 0) Assert.Single(items);
            else
            {
                var stroke = Assert.IsType<RouteStroke>(items[^2]);
                Assert.Equal(stroke.Tip?.Position ?? stroke.Points[^1], marker.Position);
            }
        }
    }

    [Theory]
    [InlineData(24)]
    [InlineData(48)]
    public void AllThreePictogramsAreDistinctAndKeepTheirPixelDiameterAcrossZoom(int diameter)
    {
        var size = new FrameSize(96, 96);
        var renderer = new Direct2DFrameRenderer();
        var scene = new FrameScene(new(0, 0, 0, 0), []);
        var center = new MapPoint(500000, 100000);
        byte[] Render(ActivityIcon icon, double scale)
        {
            var pixels = new byte[size.ByteCount];
            var marker = new ActivityMarker(center, icon, diameter, new(255, 210, 40));
            renderer.Render(scene, new(center, scale), size, new(0, [marker]), pixels);
            return pixels;
        }

        var images = Enum.GetValues<ActivityIcon>().Select(icon =>
        {
            var pixels = Render(icon, 1);
            Assert.Equal(pixels, Render(icon, 0.01));
            Assert.Equal(pixels, Render(icon, 100));
            var row = Enumerable.Range(0, size.Width)
                .Where(x => pixels[48 * size.Stride + x * FrameSize.BytesPerPixel + 3] > 0);
            Assert.Equal(Enumerable.Range(48 - diameter / 2, diameter), row);
            return pixels;
        }).ToArray();
        Assert.NotEqual(images[0], images[1]);
        Assert.NotEqual(images[1], images[2]);
        Assert.NotEqual(images[0], images[2]);
    }
}
