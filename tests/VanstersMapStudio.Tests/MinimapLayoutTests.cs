using System;
using System.Linq;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MinimapLayoutTests
{
    private static AdventureProject Trip() => new("Layout", AdventureActivity.Hiking, "Trip", "North")
    {
        RouteSegments = [[new(-75.004, 46), new(-75, 46), new(-74.996, 46)]]
    };

    private static MinimapSnapshot Snapshot(bool raster = false)
    {
        var trip = Trip();
        var geometry = new RouteGeometry(trip);
        var bounds = geometry.GetBounds()!;
        var map = RouteOnlyMap.Prepare(geometry, bounds.Projection, trip.Theme.Current, trip.Layers);
        var lookup = map.LandmarkRoute(trip);
        var visit = lookup.AtDistance(map.TotalMetres)[0].Occurrence;
        var landmark = trip.AddLandmark("Trail end", visit, lookup);
        trip.EditLandmark(landmark, "Trail end", new() { Description = "North shore viewpoint" });
        var item = new Minimap(Guid.NewGuid(), "Finish", 960, 720, landmark.Id, null)
            { Layout = MinimapLayout.Default };
        if (raster)
        {
            MinimapAttributionTests.AttachMap(trip, "None");
            var transform = new FrameTransform(bounds.Fit(item.Size), item.Size);
            map = map.WithBaseMap(new MapRaster(transform.ScreenToWorld(new(-100, -100)),
                transform.ScreenToWorld(new(1060, 820)), new(1, 1), [20, 40, 60, 255]));
        }
        return new(trip, item, map, bounds);
    }

    [Theory]
    [InlineData(false, 50, 50)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 100, 100)]
    [InlineData(true, 50, 100)]
    public void AutomaticLabelsFitInsideThePanel(bool local, int x, int y)
    {
        var snapshot = Snapshot();
        var frame = snapshot.EvaluatePreview("Finish", new(960, 720),
            camera: new() { Local = local, XPercent = x, YPercent = y });
        Assert.Equal("Trail end\nNorth shore viewpoint", Assert.Single(frame.State.Foreground.OfType<MapText>()).Text);
        var fonts = new Direct2DFrameRenderer().Render(frame.Scene, frame.Camera, frame.Size, frame.State,
            new byte[frame.Size.ByteCount]);
        Assert.True(snapshot.TitleArea(frame.Size).Contains(Assert.Single(fonts.Labels).InkBounds!.Value));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(50, false)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    public void DecodedPngMasksEveryCornerAndFadesOnlyTheBackground(int opacity, bool raster)
    {
        var layout = MinimapLayout.Default with { OpacityPercent = opacity, Labels = MinimapLabels.None };
        var frame = Snapshot(raster).EvaluatePreview("Finish", new(960, 720), layout: layout);
        Assert.Empty(frame.State.Foreground.OfType<MapText>());
        var size = frame.Size;
        var pixels = new byte[size.ByteCount];
        PngPixels.RenderStraightBgra(new Direct2DFrameRenderer(), frame.Scene, frame.Camera, size, frame.State, pixels);
        var decoded = PngAlphaTests.EncodeAndDecode(size, pixels);
        int Alpha(int x, int y) => decoded[y * size.Stride + x * 4 + 3];
        foreach (int x in new[] { 0, 959 })
            foreach (int y in new[] { 0, 719 })
                Assert.Equal(0, Alpha(x, y));
        Assert.InRange(Alpha(480, 100), opacity * 255 / 100, (opacity * 255 + 99) / 100);
        Assert.Equal(255, Alpha(480, 360));
        if (opacity == 100) Assert.InRange(Alpha(7, 6), 1, 254);
    }

    [Fact]
    public async Task PortraitPreviewScalesCornersWithoutChangingTheSavedLayout()
    {
        var trip = Trip();
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        view.DistanceInput = "20";
        await view.FindDistanceAsync();
        using var editor = view.OpenMinimap(true)!;
        editor.Width = "1920";
        editor.Height = "2880";
        editor.Radius = "240";
        await editor.PreviewAsync();
        Assert.Null(editor.Error);
        var image = editor.Preview!;
        Assert.Equal(960, image.PixelWidth);
        Assert.Equal(1440, image.PixelHeight);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        Assert.Equal(0, pixels[3]);
        Assert.Equal(255, pixels[150 * 4 + 3]);
        Assert.True(editor.Apply());
        var saved = Assert.Single(trip.Minimaps);
        Assert.Equal(240, saved.Layout.CornerRadius);
        Assert.Equal(new FrameSize(1920, 2880), saved.Size);
        using var reopened = view.OpenMinimap(false)!;
        var check = reopened.CreateOutputCheck();
        Assert.Single(check.Choices);
        Assert.Equal(saved.Size, check.Estimate!.Size);
        check.Width = "1052";
        check.Height = "789";
        Assert.True(check.UseSize());
        Assert.Equal("1052", reopened.Width);
        Assert.Equal("789", reopened.Height);
        Assert.Same(saved, Assert.Single(trip.Minimaps));
    }

    [Fact]
    public async Task InvalidDraftDoesNotApplyAndNameOnlyKeepsTheMarker()
    {
        var trip = Trip();
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        view.DistanceInput = "20";
        await view.FindDistanceAsync();
        using var editor = view.OpenMinimap(true)!;
        Assert.Equal("24", editor.Radius);
        Assert.Equal("16", editor.Padding);
        editor.Padding = "360";
        Assert.False(editor.Apply());
        Assert.Empty(trip.Minimaps);
        editor.Padding = "110";
        editor.Opacity = "45";
        editor.Density = MinimapLabels.Name;
        Assert.True(editor.Apply());
        var layout = Assert.Single(trip.Minimaps).Layout;
        Assert.Equal(45, layout.OpacityPercent);
        var frame = Snapshot().EvaluatePreview("Finish", new(960, 720), layout: layout);
        Assert.Equal("Trail end", Assert.Single(frame.State.Foreground.OfType<MapText>()).Text);
        var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
        Assert.True(new FrameTransform(frame.Camera, frame.Size).WorldToScreen(symbol.Position).X < 850);
    }
}
