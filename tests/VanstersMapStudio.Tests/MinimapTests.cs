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
using VanstersMapStudio.Tests.Fixtures;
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
    public async Task ReopenedCrossingMinimapsMatchIntroStrokesAndPixelsAtEachVisit()
    {
        // Four equal equatorial legs put the two visits exactly at 25% and 75%.
        const double step = 1d / 1024;
        var trip = new AdventureProject("Passes", AdventureActivity.Hiking, "Loop", "North")
        {
            RouteSegments = [[new(-75 - step, 0), new(-75, 0), new(-75 + step, 0),
                new(-75, 0), new(-75 - step, 0)]]
        };
        trip.SetOutput(12, ExportPreset.Default, new PhaseStarts(1, 2, 10));
        // Isolate the route pixels from the different intro and minimap symbols.
        trip.SetLayers(trip.Layers with { Markers = new(false, 100), Labels = new(false, 100) });
        var lookup = Prepare(trip).LandmarkRoute(trip);
        var projection = new RouteGeometry(trip).GetBounds()!.Projection;
        var visits = lookup.Near(projection.Project(new(-75, 0)), 1);
        Assert.Equal(2, visits.Length);
        var later = trip.AddLandmark("Return", visits[1].Occurrence, lookup);
        var first = new Minimap(Guid.NewGuid(), "First", 640, 360, null, visits[0].Occurrence);
        var second = new Minimap(Guid.NewGuid(), "Second", 640, 360, later.Id, null);
        trip.ApplyMinimap(first, null, lookup);
        trip.ApplyMinimap(second, null, lookup);

        var folder = Directory.CreateTempSubdirectory("Minimap progress ");
        try
        {
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            var storage = new ProjectStorage();
            var limits = new ResourceLimits(new());
            await storage.SaveAsync(trip, path, limits);
            var opened = (await storage.OpenAsync(path, limits)).Project;
            var bounds = new RouteGeometry(opened).GetBounds()!;
            var map = Prepare(opened);
            var intro = new IntroSnapshot(opened.Output, map, bounds, null, opened.Margins);
            var renderer = new Direct2DFrameRenderer();
            using var view = new MapViewportViewModel(opened, renderer, readOnly: true);
            await view.LoadAsync();
            foreach (int index in new[] { 1, 0, 1 })
            {
                var composition = opened.Minimaps[index];
                var size = composition.Size;
                var snapshot = new MinimapSnapshot(opened, composition, map, bounds);
                int frameIndex = index == 0 ? 120 : 240;
                Assert.Equal(visits[index].Occurrence, snapshot.Visit);
                Assert.Equal(snapshot.Visit.DistanceMetres, intro.Schedule.DistanceAt(frameIndex, map.TotalMetres));
                var expected = intro.EvaluatePreview(frameIndex, size);
                var actual = snapshot.EvaluatePreview(composition.Name, size);
                Assert.Equal(expected.State.Foreground.OfType<RouteStroke>(), actual.State.Foreground.OfType<RouteStroke>());
                var reference = new byte[size.ByteCount];
                renderer.Render(expected.Scene, expected.Camera, size, expected.State, reference);
                view.SelectedMinimap = composition;
                using var editor = view.OpenMinimap(false)!;
                await editor.PreviewAsync();
                var pixels = new byte[size.ByteCount];
                editor.Preview!.CopyPixels(pixels, size.Stride, 0);
                Assert.True(Accuracy.ChannelsMatch(reference, pixels, Accuracy.RenderChannel));
                var theme = opened.Theme.Current;
                Assert.Equal(theme.Progress, At(160));
                Assert.Equal(index == 0 ? theme.Route : theme.Progress, At(480));

                Rgba At(int x)
                {
                    int offset = size.Height / 2 * size.Stride + x * FrameSize.BytesPerPixel;
                    return new(pixels[offset + 2], pixels[offset + 1], pixels[offset], pixels[offset + 3]);
                }
            }
        }
        finally { folder.Delete(true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(100)]
    public void ProgressUsesExactDistanceAndPreservesTheVisitSymbol(int percent)
    {
        var trip = Trip();
        var map = Prepare(trip);
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var lookup = map.LandmarkRoute(trip);
        var visit = lookup.AtDistance(map.TotalMetres * (percent / 100d))[0].Occurrence;
        var item = new Minimap(Guid.NewGuid(), "Stop", 960, 720, null, visit);
        var color = new Rgba(15, 126, 205);
        trip.Theme.SetOverrides(new() { Progress = color, ProgressWidthPixels = 12 });
        var snapshot = new MinimapSnapshot(trip, item, map, bounds);
        var frame = snapshot.EvaluatePreview(item.Name, item.Size);
        var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
        Assert.Equal(bounds.Projection.Project(visit.Location), symbol.Position);
        var full = Assert.Single(frame.Scene.Layers.OfType<RouteStroke>());
        Assert.Equal(trip.Theme.Current.Route, full.Color);
        var progress = frame.State.Foreground.OfType<RouteStroke>();
        if (percent == 0) Assert.Empty(progress);
        else
        {
            var stroke = Assert.Single(progress);
            Assert.Equal(color, stroke.Color);
            Assert.Equal(12, stroke.WidthPixels);
            Assert.True(stroke.Points == full.Points);
            if (percent == 100) Assert.Null(stroke.Tip);
            else
            {
                var end = RouteDistances.Measure(trip.RouteSegments).PositionAt(visit.DistanceMetres)!.Value;
                Assert.Equal(new StrokeTip(visit.StartIndex, end.Project(bounds.Projection)), stroke.Tip);
            }
        }
        Assert.Throws<OperationCanceledException>(() => snapshot.EvaluatePreview(item.Name, item.Size, new(true)));
    }

    [Theory]
    [InlineData(960, 720, 50, 50)]
    [InlineData(701, 421, 25, 75)]
    [InlineData(180, 320, 0, 100)]
    [InlineData(320, 180, 100, 0)]
    public void LocalCameraMovesTheFrameWithoutChangingProgress(int width, int height, double x, double y)
    {
        var trip = Trip();
        var map = Prepare(trip);
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var visit = map.LandmarkRoute(trip).AtDistance(map.TotalMetres)[0].Occurrence;
        var composition = new Minimap(Guid.NewGuid(), "Finish", width, height, null, visit);
        var snapshot = new MinimapSnapshot(trip, composition, map, bounds);
        var size = composition.Size;
        var overview = snapshot.EvaluatePreview(composition.Name, size);
        var transform = new FrameTransform(overview.Camera, size);
        var symbol = Assert.Single(overview.State.Foreground.OfType<LandmarkSymbol>());
        double radius = symbol.SizePixels / 2;
        foreach (var point in trip.RouteSegments[0])
        {
            var pixel = transform.WorldToScreen(bounds.Projection.Project(point));
            Assert.InRange(pixel.X, radius, width - radius);
            Assert.InRange(pixel.Y, radius, height - radius);
        }
        var settings = new MinimapCamera { Local = true, Zoom = 3.5, XPercent = x, YPercent = y };
        var local = snapshot.EvaluatePreview(composition.Name, size, camera: settings);
        Assert.Equal(overview.Camera.MetresPerPixel / 3.5, local.Camera.MetresPerPixel);
        Assert.Equal(symbol, Assert.Single(local.State.Foreground.OfType<LandmarkSymbol>()));
        Assert.Equal(overview.State.Foreground.OfType<RouteStroke>(), local.State.Foreground.OfType<RouteStroke>());
        var marker = new FrameTransform(local.Camera, size).WorldToScreen(symbol.Position);
        Assert.InRange(marker.X, radius, width - radius);
        Assert.InRange(marker.Y, radius, height - radius);
        if (x is > 0 and < 100) Assert.Equal(width * x / 100, marker.X, 5);
        if (y is > 0 and < 100) Assert.Equal(height * y / 100, marker.Y, 5);
        Assert.Equal(overview.Camera, snapshot.EvaluatePreview(composition.Name, size).Camera);
    }

    [Fact]
    public void MaximumZoomOnVeryShortRoutesKeepsTheSymbolInsideTheFrame()
    {
        var trip = new AdventureProject("Short", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75, 46), new(-75, 46.000000001)]]
        };
        var map = Prepare(trip);
        var visit = map.LandmarkRoute(trip).AtDistance(0)[0].Occurrence;
        var composition = new Minimap(Guid.NewGuid(), "Start", 960, 720, null, visit)
            { Camera = new() { Local = true, Zoom = MinimapCamera.MaximumZoom, YPercent = 0 } };
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var snapshot = new MinimapSnapshot(trip, composition, map, bounds);
        var frame = snapshot.EvaluatePreview(composition.Name, composition.Size);
        var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
        var pixel = new FrameTransform(frame.Camera, frame.Size).WorldToScreen(symbol.Position);
        Assert.InRange(pixel.Y, symbol.SizePixels / 2, frame.Size.Height - symbol.SizePixels / 2);
        Assert.Equal(bounds.Fit(frame.Size).MetresPerPixel / MinimapCamera.MaximumZoom, frame.Camera.MetresPerPixel);
    }

    [Fact]
    public async Task LocalCameraDraftValidatesAndRendersAtTheRequestedPosition()
    {
        var trip = Trip();
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        view.DistanceInput = "100";
        await view.FindDistanceAsync();
        using var editor = view.OpenMinimap(true)!;
        Assert.False(editor.Local);
        editor.Local = true;
        editor.Width = "32";
        Assert.False(editor.Apply());
        editor.Width = "3840";
        editor.Height = "2160";
        foreach (string invalid in new[] { "0", "-1", "4097", "NaN", "Infinity", "bad" })
        {
            editor.Zoom = invalid;
            Assert.False(editor.Apply());
        }
        editor.Zoom = "5";
        editor.MarkerX = "-1";
        Assert.False(editor.Apply());
        editor.MarkerX = "25";
        editor.MarkerY = "101";
        Assert.False(editor.Apply());
        Assert.Empty(trip.Minimaps);
        editor.MarkerY = "75";
        await editor.PreviewAsync();
        Assert.Null(editor.Error);
        var image = Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapSource>(editor.Preview);
        Assert.Equal(1440, image.PixelWidth);
        var pixel = new byte[4];
        image.CopyPixels(new System.Windows.Int32Rect(image.PixelWidth / 4, image.PixelHeight * 3 / 4, 1, 1), pixel, 4, 0);
        Assert.Equal(trip.Theme.Current.Landmark, new Rgba(pixel[2], pixel[1], pixel[0], pixel[3]));
        editor.Zoom = "7";
        Assert.Null(editor.Preview);
        Assert.True(editor.Apply());
        var saved = Assert.Single(trip.Minimaps);
        Assert.Equal(new MinimapCamera { Local = true, Zoom = 7, XPercent = 25, YPercent = 75 }, saved.Camera);
        using var restore = view.OpenMinimap(false)!;
        Assert.Equal("7", restore.Zoom);
        restore.Local = false;
        Assert.True(restore.Apply());
        Assert.False(trip.Minimaps[0].Camera.Local);
        Assert.Equal(saved.Visit, trip.Minimaps[0].Visit);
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
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var map = Prepare(trip);
        var snapshot = new MinimapSnapshot(trip, item, map, bounds);
        var frame = snapshot.EvaluatePreview(item.Name, item.Size);
        var completed = Assert.Single(frame.State.Foreground.OfType<RouteStroke>());
        Assert.Null(completed.Tip);
        Assert.Equal(bounds.Projection.Project(trip.RouteSegments[0][1]), completed.Points[^1]);
        var symbol = Assert.Single(frame.State.Foreground.OfType<LandmarkSymbol>());
        Assert.Equal(bounds.Projection.Project(trip.RouteSegments[2][0]), symbol.Position);
        var local = snapshot.EvaluatePreview(item.Name, item.Size, camera: new() { Local = true });
        Assert.Equal(symbol.Position, local.Camera.Center);
        Assert.Equal(frame.Camera.MetresPerPixel / 4, local.Camera.MetresPerPixel);
        using var reader = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        await reader.LoadAsync();
        Assert.Null(reader.OpenMinimap(true));
        using var inspect = reader.OpenMinimap(false)!;
        Assert.False(inspect.CanEdit);
        await inspect.PreviewAsync();
        Assert.NotNull(inspect.Preview);
        var transform = new FrameTransform(frame.Camera, item.Size);
        var theme = trip.Theme.Current;
        Assert.Equal(theme.Progress, AtLongitude(-75.0025));
        Assert.Equal(theme.Background, AtLongitude(-75.001));
        Assert.Equal(theme.Route, AtLongitude(-74.999));
        Assert.False(inspect.Apply());
        Assert.Same(item, Assert.Single(trip.Minimaps));

        Rgba AtLongitude(double longitude)
        {
            var point = transform.WorldToScreen(bounds.Projection.Project(new(longitude, 46)));
            var pixel = new byte[FrameSize.BytesPerPixel];
            inspect.Preview.CopyPixels(new System.Windows.Int32Rect((int)point.X, (int)point.Y, 1, 1),
                pixel, FrameSize.BytesPerPixel, 0);
            return new(pixel[2], pixel[1], pixel[0], pixel[3]);
        }
    }

    [Fact]
    public async Task ReopenRejectsAmbiguousMissingOrCorruptAnchorsAndLegacyFilesDefaultToEmpty()
    {
        var trip = Trip();
        var lookup = Prepare(trip).LandmarkRoute(trip);
        var visit = lookup.AtDistance(100)[0].Occurrence;
        var saved = trip.AddLandmark("Creek", visit, lookup);
        var first = new Minimap(Guid.NewGuid(), "Creek", 960, 720, saved.Id, null);
        var second = new Minimap(Guid.NewGuid(), "Visit", 700, 500, null, visit)
            {
                Camera = new() { Local = true, Zoom = 2.5, XPercent = 40, YPercent = 60 },
                Layout = new() { OpacityPercent = 65, Padding = 6, CornerRadius = 12, Labels = MinimapLabels.Name }
            };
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
            var prepared = Prepare(opened);
            var snapshot = new MinimapSnapshot(opened, restored, prepared, bounds);
            var local = new MinimapSnapshot(opened, opened.Minimaps[1], prepared, bounds);
            var zoomed = local.EvaluatePreview(second.Name, second.Size);
            var position = new FrameTransform(zoomed.Camera, second.Size)
                .WorldToScreen(bounds.Projection.Project(visit.Location));
            Assert.Equal(280, position.X, 5);
            Assert.Equal(300, position.Y, 5);
            Assert.Equal(bounds.Fit(second.Size).MetresPerPixel / 2.5, zoomed.Camera.MetresPerPixel);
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
            await Reject(copy => copy[1]!["Layout"]!["OpacityPercent"] = 101);
            await Reject(copy => copy[1]!["Layout"]!["CornerRadius"] = 9999);
            await Reject(copy => copy[1]!["Layout"]!["Padding"] = -1);
            await Reject(copy => copy[1]!["Layout"]!["Labels"] = 99);
            await Reject(copy => copy[1]!["Camera"]!["Zoom"] = 0);
            await Reject(copy => copy[1]!["Camera"]!["YPercent"] = -1);
            await Reject(copy => copy[1]!["Id"] = first.Id);
            var legacy = maps.DeepClone().AsArray();
            legacy[1]!.AsObject().Remove("Camera");
            legacy[1]!.AsObject().Remove("Layout");
            document["Minimaps"] = legacy;
            File.WriteAllText(path, document.ToJsonString());
            var oldMap = (await storage.OpenAsync(path, limits)).Project.Minimaps[1];
            Assert.Equal(new MinimapCamera(), oldMap.Camera);
            Assert.Equal(new MinimapLayout(), oldMap.Layout);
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
