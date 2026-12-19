using System;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class RouteOnlyMapTests
{
    private static readonly VisibleLandmark Falls = new(new(-75, 46), "Falls");

    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.005, 46), Falls.Location, new(-74.995, 46)]]
    };

    [Theory]
    [InlineData(1280, 720, true)]
    [InlineData(960, 720, false)]
    public void NoDatasetNeededForRouteProgressStarAndText(int width, int height, bool opaque)
    {
        var project = Trip();
        Assert.Empty(project.Assets);
        Assert.Empty(project.Sources.Records);
        var route = new RouteGeometry(project);
        var bounds = route.GetBounds()!;
        var renderer = new Direct2DFrameRenderer();
        var theme = project.Theme.Current;
        var settings = project.Layers with { Background = new(opaque, 100) };
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, settings);
        var size = new FrameSize(width, height);
        var camera = bounds.Fit(size);
        var labels = MapLabelLayout.Prepare(project.Labels, theme, bounds.Projection, renderer);
        var state = map.At(12, map.TotalMetres / 4, camera, size, labels, project.Margins, [Falls]);
        Assert.Equal(12, state.FrameIndex);
        var items = map.Scene.InDrawOrder(state).ToArray();
        Assert.DoesNotContain(items, item => item is MapRaster);
        Assert.Equal([theme.Route, theme.Progress], items.OfType<RouteStroke>().Select(s => s.Color));
        Assert.IsType<ActivityMarker>(items.Last(item => item.Layer == MapLayer.Markers));
        var star = Assert.Single(items.OfType<LandmarkSymbol>());
        Assert.Equal(LandmarkIcon.Star, star.Icon);
        Assert.Equal(bounds.Projection.Project(Falls.Location), star.Position);
        Assert.Equal(theme.StarSizePixels, star.SizePixels);
        Assert.Equal(["Lake", "North", "Falls"], items.OfType<MapText>().Select(t => t.Text));
        Assert.Equal(project.Labels.HaloPixels, items.OfType<MapText>().Last().HaloPixels);

        var preview = PreviewBitmap.Render(renderer, map.Scene, camera, size, state, out var fonts);
        Assert.Equal(3, fonts.Labels.Length);
        var pixels = new byte[size.ByteCount];
        preview.CopyPixels(pixels, size.Stride, 0);
        var output = new byte[size.ByteCount];
        PngPixels.RenderStraightBgra(renderer, map.Scene, camera, size, state, output);
        var decoded = PngAlphaTests.EncodeAndDecode(size, output);
        var center = new FrameTransform(camera, size).WorldToScreen(star.Position);
        int offset = (int)center.Y * size.Stride + (int)center.X * FrameSize.BytesPerPixel;
        foreach (var frame in new[] { pixels, decoded })
        {
            Assert.Equal(opaque ? 255 : 0, frame[3]);
            Assert.Equal(opaque ? theme.Background.G : 0, frame[1]);
            Assert.Equal(theme.Landmark.R, frame[offset + 2]);
            Assert.Equal(theme.Landmark.G, frame[offset + 1]);
            Assert.Equal(255, frame[offset + 3]);
            Assert.Equal(theme.Progress.R, frame[height / 2 * size.Stride + width / 8 * 4 + 2]);
            Assert.Equal(theme.Route.R, frame[height / 2 * size.Stride + width * 7 / 8 * 4 + 2]);
        }
    }

    [Fact]
    public void ZoomKeepsStarAndNameTogetherAndStyleChangesPreservePriorFrames()
    {
        var project = Trip();
        var route = new RouteGeometry(project);
        var projection = route.GetBounds()!.Projection;
        var theme = project.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, projection, theme, project.Layers);
        var size = new FrameSize(320, 240);
        var center = projection.Project(Falls.Location);
        var renderer = new Direct2DFrameRenderer();
        byte[] Render(double scale)
        {
            var camera = new FrameCamera(center, scale);
            var state = map.At(0, 0, camera, size, null, project.Margins, [Falls]);
            var star = Assert.Single(state.Foreground.OfType<LandmarkSymbol>());
            var text = Assert.Single(state.Foreground.OfType<MapText>());
            var transform = new FrameTransform(camera, size);
            Assert.Equal(30, transform.WorldToScreen(text.TopLeft).X - transform.WorldToScreen(star.Position).X, 6);
            Assert.True(transform.WorldToScreen(text.TopLeft).Y < transform.WorldToScreen(star.Position).Y);
            var frame = new byte[size.ByteCount];
            renderer.Render(new FrameScene(default, [star]), camera, size, new(0, []), frame);
            return frame;
        }
        var original = Render(1);
        Assert.Equal(original, Render(0.125));
        Assert.Equal(original, Render(8));
        var updated = map.WithStyle(theme with { RouteWidthPixels = 10 },
            project.Layers with { Markers = new(false, 100) });
        var before = Assert.IsType<RouteStroke>(Assert.Single(map.Scene.Layers));
        var after = Assert.IsType<RouteStroke>(Assert.Single(updated.Scene.Layers));
        Assert.Equal(theme.RouteWidthPixels, before.WidthPixels);
        Assert.Equal(10, after.WidthPixels);
        Assert.True(before.Points == after.Points);
        var hidden = updated.At(1, 0, new(center, 1), size, null, project.Margins, [Falls]);
        Assert.DoesNotContain(updated.Scene.InDrawOrder(hidden), item => item.Layer == MapLayer.Markers);
        Assert.True(map.Scene.Display.Markers.Visible);
    }

    [Fact]
    public void MissingTravelInvalidLandmarksAndCancellationCannotReturnSuccessfulFrames()
    {
        var project = Trip();
        var route = new RouteGeometry(project);
        var projection = route.GetBounds()!.Projection;
        var theme = project.Theme.Current;
        var empty = new RouteGeometry(new AdventureProject("Empty", AdventureActivity.Hiking, "Lake", "North"));
        Assert.Throws<ArgumentException>(() => RouteOnlyMap.Prepare(empty, projection, theme, project.Layers));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => RouteOnlyMap.Prepare(route, projection, theme, project.Layers, cancelled));
        var map = RouteOnlyMap.Prepare(route, projection, theme, project.Layers);
        FrameState Frame(VisibleLandmark landmark, CancellationToken token = default) =>
            map.At(0, 0, new(default, 1), new(320, 200), null, project.Margins, [landmark], token: token);
        Assert.ThrowsAny<ArgumentException>(() => Frame(Falls with { Location = new(double.NaN, 46) }));
        Assert.Throws<ArgumentException>(() => Frame(Falls with { Name = " " }));
        Assert.Throws<OperationCanceledException>(() => Frame(Falls, cancelled));
    }
}
