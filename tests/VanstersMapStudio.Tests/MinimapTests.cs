using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MinimapTests
{
    private sealed class DelayedRenderer : IFrameRenderer, IDisposable
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Resume { get; } = new();

        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            new Direct2DFrameRenderer().Measure(text, font, token);

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            if (!Resume.Wait(TimeSpan.FromSeconds(5), cancellationToken)) throw new TimeoutException();
            destination.Clear();
            return new([]);
        }

        public void Dispose() => Resume.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingOrChangingADraftDiscardsThePendingFrame(bool close)
    {
        var trip = Trip();
        using var renderer = new DelayedRenderer();
        using var view = new MapViewportViewModel(trip, renderer);
        await view.LoadAsync();
        view.DistanceInput = "20";
        await view.FindDistanceAsync();
        using var editor = view.OpenMinimap(true)!;
        var render = editor.PreviewAsync();
        await renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (close) editor.Dispose();
        else editor.Width = "700";
        renderer.Resume.Set();
        await render;
        Assert.Null(editor.Preview);
        Assert.Empty(trip.Minimaps);
        if (close) Assert.False(editor.Apply());
    }

    private static AdventureProject Trip() => new("Loop", AdventureActivity.Hiking, "Loop", "North")
    {
        RouteSegments = [[new(-75.003, 46), new(-75, 46), new(-74.997, 46), new(-75, 46), new(-75, 46.002)]]
    };

    private static RouteOnlyMap Prepare(AdventureProject project)
    {
        var route = new RouteGeometry(project);
        return RouteOnlyMap.Prepare(route, route.GetBounds()!.Projection, project.Theme.Current, project.Layers);
    }

    [Fact]
    public async Task IndependentSettingsAndLinkedStyleFollowTheSharedRouteAndTheme()
    {
        var trip = Trip();
        var map = Prepare(trip);
        var lookup = map.LandmarkRoute(trip);
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var second = lookup.Near(bounds.Projection.Project(new(-75, 46)), 1)[1].Occurrence;
        var saved = trip.AddLandmark("Falls", second, lookup);
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        using var editor = view.OpenMinimap(true)!;
        Assert.Equal("Falls", editor.Name);
        Assert.Equal("960", editor.Width);
        editor.Width = "0";
        Assert.False(editor.Apply());
        editor.Width = "2147483647";
        Assert.False(editor.Apply());
        editor.Width = "1052";
        editor.Height = "789";
        editor.Name = " ";
        Assert.False(editor.Apply());
        Assert.Empty(trip.Minimaps);
        editor.Name = "Wide";
        await editor.PreviewAsync();
        Assert.Null(editor.Error);
        Assert.Equal(1052, editor.Preview!.PixelWidth);
        Assert.True(editor.Apply());
        var wide = Assert.Single(trip.Minimaps);
        Assert.Equal(saved.Id, wide.LandmarkId);
        Assert.Null(wide.Visit);
        Assert.Same(second, trip.LinkedLandmark(wide)!.Occurrence);
        using var other = view.OpenMinimap(true)!;
        Assert.True(other.Apply());
        var small = trip.Minimaps[1];
        Assert.NotEqual(wide.Id, small.Id);
        Assert.Equal(new FrameSize(960, 720), small.Size);
        using var stale = view.OpenMinimap(false)!;
        using var edit = view.OpenMinimap(false)!;
        edit.Width = "3840";
        edit.Height = "2160";
        await edit.PreviewAsync();
        Assert.Equal(1440, edit.Preview!.PixelWidth);
        Assert.True(edit.Apply());
        Assert.False(stale.Apply());
        Assert.Equal(small.Id, trip.Minimaps[1].Id);
        Assert.Equal(3840, trip.Minimaps[1].Width);
        Assert.Same(wide, trip.Minimaps[0]);
        Assert.Equal(960, trip.Output.Preset.MinimapWidth);
        trip.SetOutput(10, new(IntroResolution.HD, 30, 1, 800, 600, ExportPreset.Default.Control));
        Assert.Equal(1052, wide.Width);
        var updated = trip.EditLandmark(saved, "Return", new() { Icon = LandmarkIcon.Diamond,
            Description = "Creek", OffsetX = 8, FadeMilliseconds = 900 });
        var color = new Rgba(20, 160, 120);
        trip.Theme.SetOverrides(trip.Theme.Overrides with { Landmark = color });
        var intro = new IntroSnapshot(trip.Output, map.WithStyle(trip.Theme.Current, trip.Layers),
            bounds, null, trip.Margins, landmarks: trip.Landmarks);
        var final = intro.Evaluate(trip.Intro.LastFrameIndex);
        var introSymbol = Assert.Single(final.State.Foreground.OfType<LandmarkSymbol>());
        foreach (var composition in trip.Minimaps)
        {
            Assert.Same(updated, trip.LinkedLandmark(composition));
            var snapshot = new MinimapSnapshot(trip, composition, map, bounds);
            var frame = snapshot.EvaluatePreview(composition.Name, composition.Size);
            Assert.Equal(introSymbol, Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>()));
            Assert.Same(map.Scene.Layers[0], frame.Scene.Layers[0]);
            var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
            Assert.Equal(color, symbol.Color);
            Assert.Equal(LandmarkIcon.Diamond, symbol.Icon);
            Assert.Equal(bounds.Projection.Project(second.Location), symbol.Position);
            Assert.Equal("Return\nCreek", Assert.Single(frame.State.Foreground.OfType<MapText>()).Text);
        }
    }

    [Fact]
    public async Task VisitOnlyMinimapKeepsChosenGapEndpointAndAllowsReadOnlyPreview()
    {
        var trip = new AdventureProject("Gap", AdventureActivity.Hiking, "Gap", "North")
        {
            RouteSegments = [[new(-75.003, 46), new(-75.002, 46)], [], [new(-75, 46), new(-74.998, 46)]]
        };
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        view.DistanceInput = RouteDistances.Measure(trip.RouteSegments).CumulativeMetres[0][1].ToString("R");
        await view.FindDistanceAsync();
        Assert.Null(view.OpenMinimap(true));
        view.SelectedVisit = view.Visits[1];
        using var editor = view.OpenMinimap(true)!;
        Assert.True(editor.Apply());
        Assert.Empty(trip.Landmarks);
        var item = Assert.Single(trip.Minimaps);
        Assert.Null(item.LandmarkId);
        Assert.Equal(2, item.Visit!.SegmentIndex);
        using var reader = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        await reader.LoadAsync();
        Assert.Null(reader.OpenMinimap(true));
        using var inspect = reader.OpenMinimap(false)!;
        Assert.False(inspect.CanEdit);
        await inspect.PreviewAsync();
        Assert.NotNull(inspect.Preview);
        Assert.False(inspect.Apply());
        Assert.Same(item, Assert.Single(trip.Minimaps));
    }

    [Fact]
    public async Task ReopenRejectsAmbiguousMissingOrCorruptAnchorsAndLegacyFilesDefaultToEmpty()
    {
        var trip = Trip();
        var lookup = Prepare(trip).LandmarkRoute(trip);
        var visit = lookup.AtDistance(100)[0].Occurrence;
        var saved = trip.AddLandmark("Creek", visit, lookup);
        var first = new Minimap(Guid.NewGuid(), "Creek", 960, 720, saved.Id, null);
        var second = new Minimap(Guid.NewGuid(), "Visit", 700, 500, null, visit);
        trip.ApplyMinimap(first, null, lookup);
        trip.ApplyMinimap(second, null, lookup);
        saved = trip.EditLandmark(saved, "Waterfall", new() { Icon = LandmarkIcon.Triangle,
            Description = "Rapids", Color = new(40, 140, 240), OffsetX = 12, OffsetY = -8 });
        Assert.Throws<InvalidDataException>(() => Trip().ApplyMinimap(second, null, lookup));
        Assert.Throws<OperationCanceledException>(() => Trip().RestoreMinimaps([second], new(true)));
        var folder = Directory.CreateTempSubdirectory("Minimaps ");
        try
        {
            var storage = new ProjectStorage();
            var limits = new ResourceLimits(new());
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            await storage.SaveAsync(trip, path, limits);
            var opened = (await storage.OpenAsync(path, limits)).Project;
            Assert.Equal(trip.Minimaps.ToArray(), opened.Minimaps.ToArray());
            Assert.Equal(saved, opened.LinkedLandmark(first));
            var restored = opened.Minimaps[0];
            var bounds = new RouteGeometry(opened).GetBounds()!;
            var snapshot = new MinimapSnapshot(opened, restored, Prepare(opened), bounds);
            opened.EditLandmark(opened.LinkedLandmark(restored)!, "Renamed", new() { OffsetX = 2000 });
            var frame = snapshot.EvaluatePreview(restored.Name, restored.Size);
            var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
            Assert.Equal(LandmarkIcon.Triangle, symbol.Icon);
            Assert.Equal(saved.Style.Color, symbol.Color);
            var label = Assert.Single(frame.State.Foreground.OfType<MapText>());
            Assert.Equal("Waterfall\nRapids", label.Text);
            var transform = new FrameTransform(frame.Camera, frame.Size);
            var center = transform.WorldToScreen(symbol.Position);
            var text = transform.WorldToScreen(label.TopLeft);
            Assert.Equal(42, text.X - center.X, 5);
            Assert.Equal(-3 * opened.Theme.Current.LabelFont.SizePixels - 8, text.Y - center.Y, 5);
            opened.Theme.SetOverrides(new() { Background = new(17, 35, 51) });
            using var view = new MapViewportViewModel(opened, new Direct2DFrameRenderer());
            await view.LoadAsync();
            view.SelectedMinimap = restored;
            using var editor = view.OpenMinimap(false)!;
            Assert.Contains("Renamed", editor.Anchor);
            Assert.Equal("Creek", editor.Name);
            await editor.PreviewAsync();
            Assert.Contains("outside the frame", editor.Warning);
            var pixel = new byte[4];
            editor.Preview!.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
            Assert.Equal(new byte[] { 51, 35, 17, 255 }, pixel);
            var document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var maps = document["Minimaps"]!.AsArray();
            await Reject(copy => copy[0]!["LandmarkId"] = Guid.NewGuid());
            await Reject(copy => copy[1]!["Visit"]!["DistanceMetres"] = 200);
            await Reject(copy => copy[1]!["LandmarkId"] = saved.Id);
            await Reject(copy => copy[1]!["Visit"] = null);
            await Reject(copy => copy[0]!["Width"] = -1);
            await Reject(copy => copy[1]!["Id"] = first.Id);
            document.Remove("Minimaps");
            File.WriteAllText(path, document.ToJsonString());
            Assert.Empty((await storage.OpenAsync(path, limits)).Project.Minimaps);

            async Task Reject(Action<JsonArray> change)
            {
                var copy = maps.DeepClone().AsArray();
                change(copy);
                document["Minimaps"] = copy;
                File.WriteAllText(path, document.ToJsonString());
                await Assert.ThrowsAsync<InvalidDataException>(() => storage.OpenAsync(path, limits));
            }
        }
        finally { folder.Delete(true); }
    }
}
