using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ProjectRoundTripTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Portable hike ");
    private readonly ResourceLimits _limits = new(new());
    private string At(string name) => Path.Combine(_root.FullName, name);
    public void Dispose() => _root.Delete(true);

    [Fact]
    public async Task MovedProjectPreservesReviewedLayersSecondVisitAndRenderedOutputs()
    {
        var storage = new ProjectStorage();
        string original = _root.CreateSubdirectory("Original").FullName;
        var trip = await CreateTrip(original);
        var before = await ExportPair(trip, original, "Before", _ => ReviewDecision.ConfirmCommercialVideoRights);
        Assert.Equal(2, trip.CommercialUse.Approvals.Length);
        await storage.SaveAsync(trip, Path.Combine(original, "Trip.vmsproj"), _limits);

        // Leave only managed copies available under a different parent.
        Directory.Move(At("Inputs"), At("Retired"));
        string moved = At("Moved");
        Directory.Move(original, moved);
        string path = Path.Combine(moved, "Trip.vmsproj");
        var opened = await storage.OpenAsync(path, _limits);
        Assert.Empty(opened.AssetIssues);
        CheckRestored(trip, opened.Project);
        await storage.SaveAsync(opened.Project, path, _limits, opened.File);
        var again = await storage.OpenAsync(path, _limits);
        Assert.Empty(again.AssetIssues);
        CheckRestored(trip, again.Project);
        var after = await ExportPair(again.Project, moved, "After",
            _ => throw new InvalidOperationException("Unchanged layers required a new review."));
        Assert.Equal(before, after);
    }

    [Theory]
    [InlineData("Terrain", MapLayer.Terrain)]
    [InlineData("Reference route", MapLayer.ReferenceRoute)]
    public async Task ImportedLayerEditsRefreshAndReopenWithoutLosingOpacity(string name, MapLayer layer)
    {
        var trip = await CreateTrip(_root.CreateSubdirectory("Project").FullName);
        string path = At("Project/Trip.vmsproj");
        await new ProjectStorage().SaveAsync(trip, path, _limits);
        using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        using (var view = shell.CreateViewport())
        {
            await view.ResizeAsync(new(960, 720));
            await view.LoadAsync();
            var row = view.LayerRows.Single(item => item.Name == name);
            var original = await PixelsAsync(view);
            var camera = view.Camera;
            var refresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(view.Image)) refresh.TrySetResult();
            };
            row.Opacity = 24;
            await refresh.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var faded = await PixelsAsync(view);
            Assert.False(original.AsSpan().SequenceEqual(faded));
            row.Visible = false;
            var hidden = await PixelsAsync(view);
            Assert.False(faded.AsSpan().SequenceEqual(hidden));
            row.Visible = true;
            await row.VisibilityChange;
            Assert.Null(row.Error);
            var shownAgain = await PixelsAsync(view);
            Assert.True(faded.AsSpan().SequenceEqual(shownAgain));
            Assert.Equal(camera, view.Camera);
            row.Visible = false;
        }
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        Assert.Equal(new LayerDisplay(false, 24), shell.Project!.Layers[layer]);
        using var reopened = shell.CreateViewport();
        await reopened.ResizeAsync(new(960, 720));
        await reopened.LoadAsync();
        var restored = reopened.LayerRows.Single(item => item.Name == name);
        var before = await PixelsAsync(reopened);
        restored.Visible = true;
        await restored.VisibilityChange;
        Assert.Equal(new LayerDisplay(true, 24), shell.Project.Layers[layer]);
        var shown = await PixelsAsync(reopened);
        Assert.False(before.AsSpan().SequenceEqual(shown));
        restored.Visible = false;
        await PixelsAsync(reopened);
        var id = layer == MapLayer.Terrain ? trip.BaseMap!.AssetId : trip.ReferenceAssetId!.Value;
        await File.WriteAllTextAsync(At("Project/" + trip.Assets[id].RelativePath), "changed");
        restored.Visible = true;
        await restored.VisibilityChange;
        Assert.False(restored.Visible);
        Assert.Contains(name, restored.Error);
        Assert.Equal(new LayerDisplay(false, 24), shell.Project.Layers[layer]);
    }

    private static async Task<byte[]> PixelsAsync(MapViewportViewModel view)
    {
        await view.PanAsync(0, 0);
        Assert.NotNull(view.Image);
        var pixels = new byte[view.Size.ByteCount];
        view.Image.CopyPixels(pixels, view.Size.Stride, 0);
        return pixels;
    }

    private async Task<AdventureProject> CreateTrip(string folder)
    {
        var trip = new AdventureProject("Loop", AdventureActivity.Hiking, "Ridge", "North");
        var inputs = _root.CreateSubdirectory("Inputs");
        string recording = Path.Combine(inputs.FullName, "recording.gpx");
        await File.WriteAllTextAsync(recording, """
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
              <trk><trkseg>
                <trkpt lon="-75.003" lat="46"/><trkpt lon="-75" lat="46"/>
                <trkpt lon="-74.997" lat="46"/><trkpt lon="-75" lat="46"/>
                <trkpt lon="-75" lat="46.002"/>
              </trkseg></trk>
            </gpx>
            """);
        trip.ImportRecording(await new RecordingImporter().ImportAsync(recording, folder, trip.Grid, _limits, default));
        var route = new RouteGeometry(trip);
        var projection = route.GetBounds()!.Projection;
        var center = projection.Project(new(-75, 46));
        string terrain = Path.Combine(inputs.FullName, "terrain.png");
        var size = new FrameSize(100, 100);
        byte[] pixels = new byte[size.ByteCount];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(i / size.Stride);
            pixels[i + 3] = 255;
        }
        OutputValidationTests.Save(terrain, size, pixels);
        await new OfflineMapStore(trip, folder, _limits).ImportAsync(terrain,
            CommercialUseTests.Sample() with { Attribution = "Test terrain" },
            _ => new RasterExtent(32618, center.Easting - 500, center.Northing + 500,
                center.Easting + 500, center.Northing - 500), default);
        string reference = Path.Combine(inputs.FullName, "reference.gpx");
        await File.WriteAllTextAsync(reference, """
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
              <rte><rtept lon="-75.002" lat="46.001"/><rtept lon="-74.998" lat="46.001"/></rte>
            </gpx>
            """);
        await new ReferenceRouteStore(trip, folder, _limits).ImportAsync(reference,
            CommercialUseTests.Sample() with { Attribution = "Test trail" }, default);
        trip.ShowReference(trip.ReferenceTerms!);
        trip.SetLayers(trip.Layers with { Terrain = new(true, 75), ReferenceRoute = new(true, 60) });
        trip.Theme.SetOverrides(new() { RouteWidthPixels = 7.5f, Progress = new(192, 45, 42) });
        trip.SetOutput(10.25m, new(IntroResolution.HD, 30000, 1001, 960, 720, new(RateMode.Bitrate, 12)),
            new PhaseStarts(1.25m, 3, 9), TravelEasing.EaseInOut);
        var lookup = RouteOnlyMap.Prepare(route, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
        var visits = lookup.Near(center, 1);
        Assert.Equal(2, visits.Length);
        var landmark = trip.AddLandmark("Return", visits[1].Occurrence, lookup);
        trip.ApplyMinimap(new Minimap(Guid.NewGuid(), "Return panel", 960, 720, landmark.Id, null)
        {
            Camera = new() { Local = true, Zoom = 2.5, XPercent = 40, YPercent = 55 },
            Layout = new() { Padding = 18, CornerRadius = 30, OpacityPercent = 90 }
        }, null, lookup);
        return trip;
    }

    private static void CheckRestored(AdventureProject expected, AdventureProject actual)
    {
        Assert.Equal(expected.ProjectId, actual.ProjectId);
        Assert.Equal(new ProjectGrid(18, Hemisphere.North), actual.Grid);
        Assert.Equal(expected.BaseMap, actual.BaseMap);
        Assert.Equal(expected.ReferencePermission, actual.ReferencePermission);
        Assert.Equal(expected.RecordingAssetId, actual.RecordingAssetId);
        Assert.Equal(expected.ReferenceAssetId, actual.ReferenceAssetId);
        Assert.NotNull(actual.Recording);
        Assert.Equal(Assert.Single(expected.RouteSegments).ToArray(), Assert.Single(actual.RouteSegments).ToArray());
        Assert.Equal(3, actual.Assets.Count);
        foreach (var asset in expected.Assets.Values)
        {
            Assert.Equal(asset, actual.Assets[asset.Id]);
            Assert.False(Path.IsPathRooted(asset.RelativePath));
            Assert.Equal(expected.Sources.Find(asset.SourceId), actual.Sources.Find(asset.SourceId));
        }
        Assert.True(expected.CommercialUse.Approvals.ToHashSet().SetEquals(actual.CommercialUse.Approvals));
        Assert.Equal(expected.Layers, actual.Layers);
        Assert.Equal(expected.Theme.Current, actual.Theme.Current);
        Assert.Equal(expected.Intro.Seconds, actual.Intro.Seconds);
        Assert.Equal(expected.Output.CustomPhases, actual.Output.CustomPhases);
        Assert.Equal(expected.Output.Easing, actual.Output.Easing);
        Assert.Equal(expected.Output.Preset, actual.Output.Preset);
        Assert.Equal(Assert.Single(expected.Landmarks), Assert.Single(actual.Landmarks));
        Assert.Equal(Assert.Single(expected.Minimaps), Assert.Single(actual.Minimaps));
    }

    private sealed record RenderedOutput(FrameSize Size, string PixelDigest, string Credits);

    private async Task<(RenderedOutput Intro, RenderedOutput Panel)> ExportPair(AdventureProject trip, string folder,
        string prefix, Func<LicenceReview, ReviewDecision> review)
    {
        var coordinator = new ExportCoordinator(() => new(), WindowsPng.EncodeAsync);
        var prompts = new ExportPrompts(review, _ => true, (_, _) => throw new InvalidOperationException());
        async Task<RenderedOutput> Capture(ExportRequest request)
        {
            Assert.True((await coordinator.ExportAsync(trip, folder, request, prompts, new())).Committed);
            var credits = await File.ReadAllTextAsync(request.Destination + ".credits.txt");
            Assert.Contains("Test terrain", credits);
            Assert.Contains("Test trail", credits);
            using var input = File.OpenRead(request.Destination);
            var image = Assert.Single(new PngBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad).Frames);
            Assert.Equal(PixelFormats.Bgra32, image.Format);
            var size = new FrameSize(image.PixelWidth, image.PixelHeight);
            var pixels = new byte[size.ByteCount];
            image.CopyPixels(pixels, size.Stride, 0);
            return new(size, Convert.ToHexString(SHA256.HashData(pixels)), credits);
        }

        return (await Capture(new(OutputKind.IntroPng, At(prefix + "Intro.png"), FrameIndex: 240)),
            await Capture(new(OutputKind.MinimapPng, At(prefix + "Panel.png"), trip.Minimaps[0].Id)));
    }
}
