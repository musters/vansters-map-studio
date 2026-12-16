using System;
using System.Text.Json;
using System.Threading;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public class ProjectProjectionTests
{
    [Fact]
    public void SavedGridAlignsRouteLandmarkAndRaster()
    {
        var control = ReferenceData.Projections[0];
        var landmark = new Wgs84Point(control.Longitude, control.Latitude);
        Wgs84Point[] segment = [new(-120.11, 34.36), landmark];
        var grid = ProjectProjection.SelectGrid(segment);
        var saved = JsonSerializer.Serialize(grid);
        var projection = new ProjectProjection(JsonSerializer.Deserialize<ProjectGrid>(saved)!);
        Assert.Equal(32610, projection.TargetEpsg);
        var route = projection.ProjectSegment(segment);
        var label = projection.Project(landmark);
        Assert.Equal(route[1], label);

        MapPoint corner = new(765014.641, 3806714.134);
        projection.ValidateRaster(32610, corner, new(766934.641, 3805274.134));
        var transform = new FrameTransform(new(new(765974.641, 3805994.134), 2), new(960, 720));
        foreach (var point in ReferenceData.Raster)
            AssertPosition(transform.WorldToScreen(new(point.Easting, point.Northing)), point.X, point.Y);
        AssertPosition(transform.WorldToScreen(label), 480.5, 360.5);
        AssertPosition(transform.WorldToScreen(route[1]), 480.5, 360.5);
        AssertPosition(transform.WorldToScreen(corner), 0, 0);
    }

    private static void AssertPosition(PixelPoint point, double x, double y)
    {
        Assert.True(Accuracy.Within(x, point.X, Accuracy.AlignmentPixels));
        Assert.True(Accuracy.Within(y, point.Y, Accuracy.AlignmentPixels));
    }

    [Fact]
    public void NativeLayersFollowTheSameCameraTranslation()
    {
        var projection = new ProjectProjection(new(10, Hemisphere.North));
        var control = ReferenceData.Projections[0];
        var location = new Wgs84Point(control.Longitude, control.Latitude);
        var center = new MapPoint(control.Easting, control.Northing);
        var points = projection.ProjectSegment([new(-120.109, 34.36116666), location]);
        var topLeft = new MapPoint(center.Easting - 20, center.Northing + 20);
        var bottomRight = new MapPoint(center.Easting + 20, center.Northing - 20);
        projection.ValidateRaster(32610, topLeft, bottomRight);
        DrawItem[] layers =
        [
            new MapRaster(topLeft, bottomRight, new(1, 1), [85, 75, 48, 255]),
            new RouteStroke(points, new Rgba(230, 70, 64), 4),
            new MapText(projection.Project(location), "Peak", "Segoe UI", 20, new Rgba(255, 255, 255))
        ];

        var renderer = new Direct2DFrameRenderer();
        var size = new FrameSize(320, 240);
        var before = new byte[size.ByteCount];
        var after = new byte[size.ByteCount];
        const int east = 12, north = 8;
        var moved = new MapPoint(center.Easting + east, center.Northing + north);
        foreach (var layer in layers)
        {
            var scene = new FrameScene(default, [layer]);
            renderer.Render(scene, new(center, 1), size, new(0, []), before);
            renderer.Render(scene, new(moved, 1), size, new(0, []), after);
            Assert.Contains((byte)255, before);
            int shift = north * size.Stride - east * FrameSize.BytesPerPixel;
            Assert.True(Accuracy.ChannelsMatch(before.AsSpan(0, before.Length - shift),
                after.AsSpan(shift), Accuracy.RenderChannel));
        }
    }

    [Fact]
    public void GridSelectionUsesTheWholeExtentIncludingSharedEdges()
    {
        var west = ProjectProjection.SelectGrid([new(-78, 47), new(-81, 47)]);
        Assert.Equal(new ProjectGrid(17, Hemisphere.North), west);
        Assert.Equal(west, ProjectProjection.SelectGrid([new(-81, 47), new(-78, 47)]));
        Assert.Equal(18, ProjectProjection.SelectGrid([new(-78, 47)]).Zone);
        Assert.Equal(1, ProjectProjection.SelectGrid([new(-180, 0)]).Zone);
        Assert.Equal(60, ProjectProjection.SelectGrid([new(180, 0)]).Zone);
        Assert.Equal(new ProjectGrid(59, Hemisphere.South),
            ProjectProjection.SelectGrid([new(174, 0), new(171, -44)]));
    }

    [Theory]
    [InlineData(-78.1, 47, -77.9, 47, "zones")]
    [InlineData(179.9, 0, -179.9, 0, "Antimeridian")]
    [InlineData(-81, 1, -81, -1, "equator")]
    [InlineData(-81, 85, -81, 84, "Polar")]
    [InlineData(-81, -81, -81, -79, "Polar")]
    [InlineData(double.NaN, 0, -81, 0, "finite")]
    public void InvalidExtentsProvideGuidance(double x, double y, double x2, double y2, string reason)
    {
        var error = Assert.ThrowsAny<ArgumentException>(() =>
            ProjectProjection.SelectGrid([new(x, y), new(x2, y2)]));
        Assert.Contains(reason, error.Message);
    }

    [Fact]
    public void SavedGridIsNeverChangedToFitAnotherLayer()
    {
        var projection = new ProjectProjection(new(17, Hemisphere.North));
        Assert.Throws<ArgumentOutOfRangeException>(() => projection.Project(new(-77, 47)));
        Assert.Throws<ArgumentOutOfRangeException>(() => projection.ProjectSegment([new(-81, 47), new(-77, 47)]));
        var error = Assert.Throws<ArgumentException>(() =>
            projection.ValidateRaster(32618, new(499000, 5010000), new(501000, 5000000)));
        Assert.Contains("32617", error.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            projection.ValidateRaster(32617, new(499000, 5010000), new(999999, 5000000)));
        Assert.Equal(32617, projection.TargetEpsg);
    }

    [Fact]
    public void MissingAndInvalidGridFieldsAreNotGuessed()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ProjectGrid>("""{"Zone":17}"""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ProjectGrid>("""{"Hemisphere":"North"}"""));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProjectProjection(new(0, Hemisphere.North)));
        Assert.Throws<ArgumentException>(() => ProjectProjection.SelectGrid([]));
    }

    [Fact]
    public void CancelledSegmentProducesNoPartialGeometry()
    {
        var projection = new ProjectProjection(new(17, Hemisphere.North));
        Assert.Throws<OperationCanceledException>(() =>
            projection.ProjectSegment([new(-81, 47)], new CancellationToken(true)));
    }
}
