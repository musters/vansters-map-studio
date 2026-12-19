using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class LandmarkEditingTests
{
    private static AdventureProject Trip()
    {
        var trip = new AdventureProject("Loop", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46), new(-74.996, 46)]]
        };
        var route = new RouteGeometry(trip);
        var map = RouteOnlyMap.Prepare(route, route.GetBounds()!.Projection, trip.Theme.Current, trip.Layers);
        var search = map.LandmarkRoute(trip);
        trip.AddLandmark("First", search.AtDistance(0)[0].Occurrence, search);
        trip.AddLandmark("Falls", search.AtDistance(map.TotalMetres / 2)[0].Occurrence, search);
        return trip;
    }

    [Fact]
    public async Task CancelInvalidStaleAndNoOpEditsPreserveLiveState()
    {
        var project = Trip();
        using var view = new MapViewportViewModel(project, new Direct2DFrameRenderer());
        await view.ResizeAsync(new(960, 720));
        await view.LoadAsync();
        var original = project.Landmarks;
        int changes = 0;
        project.LandmarksChanged += (_, _) => changes++;
        var abandoned = view.CreateLandmarkEditor()!;
        abandoned.Label = "Discard";
        var draft = view.CreateLandmarkEditor()!;
        Assert.Equal("Falls", draft.Label);
        Assert.True(view.ApplyLandmark(draft));
        draft.Label = " ";
        Assert.False(view.ApplyLandmark(draft));
        draft.Label = "Return";
        draft.Horizontal = "1.25";
        Assert.False(view.ApplyLandmark(draft));
        draft.Horizontal = "12";
        draft.UseTheme = false;
        draft.Color.Text = "bad";
        Assert.False(view.ApplyLandmark(draft));
        draft.Color.Text = "#227799";
        draft.Description = new string('x', LandmarkStyle.MaxDescription + 1);
        Assert.False(view.ApplyLandmark(draft));
        Assert.True(original == project.Landmarks);
        Assert.Equal(0, changes);
        draft.Description = "River";
        draft.Fade = "-1";
        Assert.False(view.ApplyLandmark(draft));
        draft.Fade = "0";
        draft.Scale = "1.5";
        Assert.False(view.ApplyLandmark(draft));
        draft.Scale = "0";
        draft.Hold = "2147483648";
        Assert.False(view.ApplyLandmark(draft));
        Assert.True(original == project.Landmarks);
        draft.Hold = "0";
        view.ShowIntroCamera = true;
        view.IntroFrame = 123;
        Assert.True(view.ApplyLandmark(draft));
        Assert.True(view.ShowIntroCamera);
        Assert.Equal(123, view.IntroFrame);
        Assert.False(view.ApplyLandmark(abandoned));
        Assert.Equal(1, changes);
        Assert.Same(original[0], project.Landmarks[0]);
        var reset = view.CreateLandmarkEditor()!;
        reset.UseTheme = true;
        Assert.True(view.ApplyLandmark(reset));
        Assert.Null(project.Landmarks[1].Style.Color);
    }

    [Fact]
    public async Task OlderFilesInheritTheThemeAndInvalidSavedStylesFail()
    {
        var directory = Directory.CreateTempSubdirectory("Landmark edits ");
        try
        {
            var storage = new ProjectStorage();
            var limits = new ResourceLimits(new());
            var path = Path.Combine(directory.FullName, "Lake.vmsproj");
            await storage.SaveAsync(Trip(), path, limits);
            var document = JsonNode.Parse(File.ReadAllText(path))!;
            var item = document["Landmarks"]![0]!.AsObject();
            item.Remove("Style");
            File.WriteAllText(path, document.ToJsonString());
            var opened = await storage.OpenAsync(path, limits);
            Assert.Equal(new LandmarkStyle(), opened.Project.Landmarks[0].Style);
            item["Style"] = new JsonObject { ["HoldMilliseconds"] = -1 };
            File.WriteAllText(path, document.ToJsonString());
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.OpenAsync(path, limits));
            item["Style"] = new JsonObject { ["Icon"] = 999 };
            File.WriteAllText(path, document.ToJsonString());
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.OpenAsync(path, limits));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void RevealsFollowExactEasedDistanceInAnySeekOrder()
    {
        var trip = Trip();
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, trip.Theme.Current, trip.Layers);
        var search = map.LandmarkRoute(trip);
        trip.AddLandmark("Finish", search.AtDistance(map.TotalMetres)[0].Occurrence, search);
        var output = new ProjectOutput(10, ExportPreset.Default, new PhaseStarts(1, 2, 8), TravelEasing.EaseIn);
        var snapshot = new IntroSnapshot(output, map, bounds, null, trip.Margins, landmarks: trip.Landmarks);
        trip.EditLandmark(trip.Landmarks[1], "Changed", new());
        // Halfway through travel the eased route has covered only a quarter of its length.
        Check(240, "First", "Falls", "Finish");
        Check(150, "First");
        Check(239, "First", "Falls");
        Check(0, "First");
        Check(299, "First", "Falls", "Finish");

        void Check(int index, params string[] names)
        {
            var outputFrame = snapshot.Evaluate(index);
            var preview = snapshot.EvaluatePreview(index, new(640, 360));
            foreach (var frame in new[] { preview, outputFrame })
            {
                var items = frame.State.Foreground;
                Assert.Equal(names, items.OfType<MapText>().Select(text => text.Text));
                Assert.Equal(names.Length, items.OfType<LandmarkSymbol>().Count());
            }
        }
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(30000, 1001)]
    public void AnimationUsesFrameAgeAcrossSeeksAndOutputSizes(int numerator, int denominator)
    {
        var trip = Trip();
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var theme = trip.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, trip.Layers);
        var preset = new ExportPreset(IntroResolution.HD, numerator, denominator, 960, 720, ExportPreset.Default.Control);
        var output = new ProjectOutput(10, preset, new PhaseStarts(1, 2, 8), TravelEasing.EaseIn);
        var item = trip.EditLandmark(trip.Landmarks[1], "Falls", new()
        {
            FadeMilliseconds = 200, ScaleMilliseconds = 400, HoldMilliseconds = 100, Description = "River"
        });
        var snapshot = new IntroSnapshot(output, map, bounds, null, trip.Margins, landmarks: [item]);
        int first = Enumerable.Range(0, snapshot.Schedule.FrameCount).First(i =>
            snapshot.Schedule.DistanceAt(i, map.TotalMetres) >= item.Occurrence.DistanceMetres);
        var size = new FrameSize(640, 360);
        // Six fade steps, twelve scale steps, three hold frames and six exit steps.
        Check(17, 0.5f, 1);
        Check(-1, 0, 0);
        Check(0, 1f / 6, 1f / 12);
        Check(20, 0, 0);
        Check(14, 1, 1);
        Check(5, 1, 0.5f);
        Check(15, 5f / 6, 1);
        Check(17, 0.5f, 1);

        var renderer = new Direct2DFrameRenderer();
        var original = new byte[snapshot.OutputSize.ByteCount];
        var repeated = new byte[original.Length];
        snapshot.RenderOutput(renderer, first + 2, original);
        snapshot.RenderOutput(renderer, first + 20, repeated);
        Assert.False(original.AsSpan().SequenceEqual(repeated));
        snapshot.RenderOutput(renderer, first + 2, repeated);
        Assert.True(Accuracy.ChannelsMatch(original, repeated, Accuracy.RenderChannel));

        void Check(int age, float opacity, float scale)
        {
            int index = first + age;
            foreach (var frame in new[] { snapshot.Evaluate(index), snapshot.EvaluatePreview(index, size) })
            {
                var symbols = frame.State.Foreground.OfType<LandmarkSymbol>();
                var labels = frame.State.Foreground.OfType<MapText>();
                if (opacity == 0)
                {
                    Assert.Empty(symbols);
                    Assert.Empty(labels);
                    continue;
                }
                var symbol = Assert.Single(symbols);
                Assert.Equal(theme.StarSizePixels * scale, symbol.SizePixels, 5);
                Assert.Equal((byte)MathF.Round(255 * opacity), symbol.Color.A);
                Assert.Equal(opacity, Assert.Single(labels).Opacity, 5);
            }
        }
    }

    [Fact]
    public void ZeroEffectsAndShortHoldKeepAtLeastOneFrame()
    {
        var trip = Trip();
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var theme = trip.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, trip.Layers);
        var start = trip.EditLandmark(trip.Landmarks[0], "Start", new() { HoldMilliseconds = 1 });
        var snapshot = new IntroSnapshot(trip.Output, map, bounds, null, trip.Margins, landmarks: [start]);
        Assert.Empty(snapshot.Evaluate(1).State.Foreground.OfType<LandmarkSymbol>());
        var symbol = Assert.Single(snapshot.Evaluate(0).State.Foreground.OfType<LandmarkSymbol>());
        Assert.Equal(theme.StarSizePixels, symbol.SizePixels);
        Assert.Equal(theme.Landmark, symbol.Color);
    }

    [Fact]
    public void LabelAndHaloFadeTogetherUnderPartialLayerOpacity()
    {
        var trip = Trip();
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var theme = trip.Theme.Current;
        var layers = trip.Layers with { Background = new(false, 100), RecordedRoute = new(false, 100),
            Markers = new(false, 100), Labels = new(true, 50) };
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, layers);
        var item = trip.EditLandmark(trip.Landmarks[1], "Falls", new() { FadeMilliseconds = 200 });
        var snapshot = new IntroSnapshot(trip.Output, map, bounds, null, trip.Margins, landmarks: [item]);
        int first = Enumerable.Range(0, snapshot.Schedule.FrameCount).First(i =>
            snapshot.Schedule.DistanceAt(i, map.TotalMetres) >= item.Occurrence.DistanceMetres);
        var renderer = new Direct2DFrameRenderer();
        var size = new FrameSize(640, 360);
        var bytes = new byte[size.ByteCount];
        foreach (int age in new[] { 2, 9, 2 })
        {
            var frame = snapshot.EvaluatePreview(first + age, size);
            var label = Assert.Single(frame.State.Foreground.OfType<MapText>()) with { HaloPixels = 3 };
            renderer.Render(frame.Scene, frame.Camera, size, new(first + age, [label]), bytes);
            int peak = bytes.Where((_, index) => index % 4 == 3).Max();
            int expected = age == 2 ? 64 : 128;
            Assert.InRange(peak, expected - 2, expected + 2);
        }
    }

    [Theory]
    [InlineData(LandmarkIcon.Star)]
    [InlineData(LandmarkIcon.Diamond)]
    [InlineData(LandmarkIcon.Triangle)]
    [InlineData(LandmarkIcon.Square)]
    public void IntroAndMinimapSizedPngKeepColorTextAndPixelOffsets(LandmarkIcon icon)
    {
        var trip = Trip();
        var theme = trip.Theme.Current;
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, trip.Layers);
        var style = new LandmarkStyle { Icon = icon, Color = new Rgba(10, 180, 255),
            Description = "River", OffsetX = 11, OffsetY = -9 };
        var item = trip.EditLandmark(trip.Landmarks[1], "Falls", style);
        var snapshot = new IntroSnapshot(trip.Output, map, bounds, null, trip.Margins, landmarks: [item]);
        var renderer = new Direct2DFrameRenderer();
        int hold = snapshot.Schedule.HoldFrame;
        var frame = snapshot.Evaluate(hold);
        var intro = new byte[frame.Size.ByteCount];
        snapshot.RenderOutput(renderer, hold, intro);
        Check(frame, intro);
        var size = new FrameSize(960, 720);
        var camera = bounds.Fit(size);
        var state = map.At(0, 0, camera, size, null, trip.Margins, [new(item)]);
        var pixels = new byte[size.ByteCount];
        PngPixels.RenderStraightBgra(renderer, map.Scene, camera, size, state, pixels);
        Check(new(map.Scene, camera, size, state), PngAlphaTests.EncodeAndDecode(size, pixels));

        void Check(EvaluatedFrame evaluated, byte[] bytes)
        {
            var symbol = Assert.Single(evaluated.State.Foreground.OfType<LandmarkSymbol>());
            Assert.Equal(icon, symbol.Icon);
            var text = Assert.Single(evaluated.State.Foreground.OfType<MapText>());
            Assert.Equal("Falls\nRiver", text.Text);
            var transform = new FrameTransform(evaluated.Camera, evaluated.Size);
            var center = transform.WorldToScreen(symbol.Position);
            var origin = transform.WorldToScreen(text.TopLeft);
            Assert.Equal(41, origin.X - center.X, 5);
            Assert.Equal(-3 * theme.LabelFont.SizePixels - 9, origin.Y - center.Y, 5);
            int offset = (int)center.Y * evaluated.Size.Stride + (int)center.X * 4;
            Assert.True(bytes.AsSpan(offset, 4).SequenceEqual(new byte[] { 255, 180, 10, 255 }));
        }
    }
}
