using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ReferenceRouteTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("GPX reference ");
    private string At(string name) => Path.Combine(_folder.FullName, name);
    private readonly MainWindowViewModel _shell;
    public ReferenceRouteTests() => _shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
    private readonly ProjectProjection _projection = new(new(18, Hemisphere.North));
    private const string Recording = """
        <trk><trkseg><trkpt lon="-75.006" lat="46"/><trkpt lon="-74.994" lat="46"/></trkseg></trk>
        """;
    private const string Route = """
        <rte><rtept lat="46.001" lon="-75.004"/><rtept lat="46.001" lon="-74.996"/></rte>
        """;

    private static string Gpx(string body, string version = "1.1") =>
        $"<gpx version='{version}' xmlns='http://www.topografix.com/GPX/{version.Replace('.', '/')}'>{body}</gpx>";

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(true);
    }

    private async Task<MapImportViewModel> PrepareAsync()
    {
        Assert.True(_shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "Ontario" }, () => true));
        Assert.True(await _shell.SaveProjectAsync(At("Trip.vmsproj")), _shell.SaveStatus);
        File.WriteAllText(At("mine.gpx"), Gpx(Recording));
        Assert.True(await _shell.ImportRecordingAsync(At("mine.gpx")), _shell.SaveStatus);
        Assert.True(await _shell.SaveProjectAsync(At("Trip.vmsproj")));
        File.WriteAllText(At("official.gpx"), Gpx(Route));
        return new MapImportViewModel(At("official.gpx"), null, reference: true)
        {
            Approved = true, Original = true, Provider = "Authority", Version = "1", Licence = "Test licence",
            Credit = "Fixture", Permitted = "Local display"
        };
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.1")]
    public void TracksAndRoutesKeepSeparatePartsAndIgnoreExtensions(string version)
    {
        string mixed = Route + "<extensions>" + Route + "</extensions>" +
            Recording.Replace("</trk>", "<trkseg/><trkseg><trkpt lon='-75' lat='46'/><trkpt lon='-75' lat='46.01'/></trkseg></trk>");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(Gpx(mixed, version)));
        var parts = GpxReader.ReadReference(input, _projection, new ResourceLimits(new()), default);
        Assert.Equal(3, parts.Length);
        Assert.All(parts, part => Assert.Equal(2, part.Length));
        Assert.Equal(_projection.Project(new(-75.004, 46.001)), parts[0][0]);
        Assert.Equal(_projection.Project(new(-75.006, 46)), parts[1][0]);
        Assert.Equal(_projection.Project(new(-75, 46.01)), parts[2][1]);
        input.Position = 0;
        Assert.Throws<InvalidDataException>(() => GpxReader.ReadReference(input, _projection,
            new ResourceLimits(new(SampleCount: 5)), default));
    }

    private async Task<bool> HasReferencePixelsAsync()
    {
        using var view = _shell.CreateViewport();
        var size = new FrameSize(640, 360);
        await view.ResizeAsync(size);
        await view.LoadAsync();
        Assert.NotNull(view.Image);
        byte[] pixels = new byte[size.ByteCount];
        view.Image.CopyPixels(pixels, size.Stride, 0);
        return pixels.AsSpan().IndexOf(new byte[] { 229, 198, 88, 255 }) >= 0;
    }

    [Fact]
    public async Task ImportIsHiddenAndIndependentOfRecordingAndCommercialApproval()
    {
        var draft = await PrepareAsync();
        var project = _shell.Project!;
        var original = project.Recording;
        var geometry = project.RouteSegments;
        await _shell.ImportMapAsync(draft, default);
        Assert.True(_shell.HasUnsavedProject);
        Assert.Same(original, project.Recording);
        Assert.True(geometry == project.RouteSegments);
        var asset = project.Assets[project.ReferenceAssetId!.Value];
        Assert.NotEqual(project.RecordingAssetId, asset.Id);
        Assert.NotEqual(project.Assets[project.RecordingAssetId!.Value].SourceId, asset.SourceId);
        Assert.Equal(SourceOrigin.ThirdParty, project.Sources.Find(asset.SourceId)!.Origin);
        Assert.Equal("Fixture", SourceCredits.Capture(project).Reference);
        Assert.Equal(File.ReadAllBytes(At("official.gpx")), File.ReadAllBytes(At(asset.RelativePath)));
        Assert.False(project.Layers.ReferenceRoute.Visible);
        Assert.False(await HasReferencePixelsAsync());
        _shell.ToggleReference(_ => false);
        Assert.False(project.Layers.ReferenceRoute.Visible);
        using (var unreviewed = _shell.CreateViewport())
        {
            Assert.DoesNotContain(unreviewed.LayerRows, row => row.Name == "Reference route");
            Assert.Contains("Review reference", unreviewed.LayerHelp);
        }
        _shell.ToggleReference(review => review.CanConfirm && review.Item.ContentSha256 == asset.Sha256);
        Assert.True(project.Layers.ReferenceRoute.Visible);
        Assert.Empty(project.CommercialUse.Approvals);
        Assert.True(await HasReferencePixelsAsync());
        project.SetLayers(project.Layers with { RecordedRoute = new(false, 100) });
        Assert.True(await HasReferencePixelsAsync());
        _shell.ToggleReference(_ => throw new Exception());
        Assert.False(project.Layers.RecordedRoute.Visible);
        Assert.False(await HasReferencePixelsAsync());
        _shell.ToggleReference(_ => throw new Exception());
        Assert.True(await _shell.SaveProjectAsync(At("Trip.vmsproj")), _shell.SaveStatus);
        File.Delete(At("official.gpx"));
        Assert.True(await _shell.OpenProjectAsync(At("Trip.vmsproj"), () => false), _shell.OpenError);
        Assert.Equal(asset.Id, _shell.Project!.ReferenceAssetId);
        Assert.False(_shell.Project.Layers.RecordedRoute.Visible);
        Assert.True(await HasReferencePixelsAsync());
        Assert.Equal(original!.Distances.TotalMetres, _shell.Project.Recording!.Distances.TotalMetres);
        Assert.Empty(_shell.Project.CommercialUse.Approvals);
        File.WriteAllText(At(asset.RelativePath), Gpx(Recording));
        using var changed = _shell.CreateViewport();
        await changed.ResizeAsync(new(640, 360));
        await changed.LoadAsync();
        Assert.Null(changed.Image);
        Assert.Contains("Reference GPX unavailable", changed.Status);
        _shell.ToggleReference(_ => false);
        Assert.False(await HasReferencePixelsAsync());
    }

    [Fact]
    public async Task RestylingAndReplacingTerrainKeepOneRasterAndTheReference()
    {
        await PrepareAsync();
        var project = _shell.Project!;
        var theme = project.Theme.Current;
        var raster = new MapRaster(new(0, 1), new(1, 0), new(1, 1), [0, 0, 0, 255]);
        var replacement = raster with { };
        var map = RouteOnlyMap.Prepare(new RouteGeometry(project), _projection, theme, project.Layers)
            .WithBaseMap(raster).WithReference([[new(0, 1), new(1, 0)]]);
        var updated = map.WithStyle(theme with { RouteWidthPixels = 10 }, project.Layers).WithBaseMap(replacement);
        Assert.Same(replacement, Assert.Single(updated.Scene.Layers.OfType<MapRaster>()));
        Assert.Same(raster, Assert.Single(map.Scene.Layers.OfType<MapRaster>()));
        Assert.Same(map.Scene.Layers.Single(item => item.Layer == MapLayer.ReferenceRoute),
            updated.Scene.Layers.Single(item => item.Layer == MapLayer.ReferenceRoute));
    }

    [Fact]
    public async Task LockedReferenceAndMissingRecordingReportTheAffectedLayer()
    {
        var draft = await PrepareAsync();
        await _shell.ImportMapAsync(draft, default);
        _shell.ToggleReference(_ => true);
        var trip = _shell.Project!;
        string reference = At(trip.Assets[trip.ReferenceAssetId!.Value].RelativePath);
        string recording = At(trip.Assets[trip.RecordingAssetId!.Value].RelativePath);
        var prompts = new ExportPrompts(_ => throw new InvalidOperationException(), _ => true,
            (_, _) => throw new InvalidOperationException());
        using (File.Open(reference, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var model = _shell.CreateExport();
            Assert.False(await model.ExportAsync(At("trip.png"), prompts));
            Assert.Contains("Reference GPX", model.Status);
            Assert.Contains("hide", model.Status);
            Assert.Contains("VMS-EXPORT-", model.Status);
            Assert.True(trip.Layers.ReferenceRoute.Visible);
        }
        _shell.ToggleReference(_ => false);
        File.Move(recording, At("moved.gpx"));
        var retry = _shell.CreateExport();
        Assert.False(await retry.ExportAsync(At("trip.png"), prompts));
        Assert.Contains("Recorded GPX", retry.Status);
        Assert.Contains("Restore", retry.Status);
        Assert.DoesNotContain("hide", retry.Status);
        Assert.Contains("VMS-EXPORT-", retry.Status);
        Assert.Empty(_folder.GetFiles("trip.png*"));
        Assert.Same(trip, _shell.Project);
        Assert.True(_shell.CanManageMap);
        Assert.Equal(Gpx(Recording), File.ReadAllText(At("mine.gpx")));
    }

    [Fact]
    public async Task ChangedTermsInvalidateSavedLocalPermission()
    {
        var draft = await PrepareAsync();
        await _shell.ImportMapAsync(draft, default);
        _shell.ToggleReference(_ => true);
        var path = At("Trip.vmsproj");
        Assert.True(await _shell.SaveProjectAsync(path));
        var document = JsonNode.Parse(File.ReadAllText(path))!;
        document["Sources"]!.AsArray().Single(s => s!["Provider"]!.GetValue<string>() == "Authority")!["Licence"] = "Unknown";
        File.WriteAllText(path, document.ToJsonString());
        Assert.True(await _shell.OpenProjectAsync(path, () => false), _shell.OpenError);
        Assert.Null(_shell.Project!.ReferencePermission);
        _shell.ToggleReference(_ => true);
        Assert.False(_shell.Project.Layers.ReferenceRoute.Visible);
        Assert.Throws<InvalidOperationException>(() =>
            _shell.Project.SetLayers(_shell.Project.Layers with { ReferenceRoute = LayerDisplay.Full }));
    }

    [Fact]
    public async Task CancelledUnlicensedInvalidOrOutOfGridFilesLeaveRecordingUntouched()
    {
        var draft = await PrepareAsync();
        var original = _shell.Project!.Recording;
        draft.Approved = false;
        await Assert.ThrowsAsync<InvalidDataException>(() => _shell.ImportMapAsync(draft, default));
        draft.Approved = true;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _shell.ImportMapAsync(draft, new CancellationToken(true)));
        foreach (var xml in new[] { Gpx("<wpt lon='-75' lat='46'/>"), Gpx("<rte><rtept lon='-75' lat='46'/></rte>"),
            Gpx(Route.Replace("46.001", "NaN")), "<!DOCTYPE gpx>" + Gpx(Route), Gpx(Route) + "<more/>" })
        {
            File.WriteAllText(At("official.gpx"), xml);
            await Assert.ThrowsAsync<InvalidDataException>(() => _shell.ImportMapAsync(draft, default));
        }
        File.WriteAllText(At("official.gpx"), Gpx(Route.Replace("-75.004", "-81")));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => _shell.ImportMapAsync(draft, default));
        Assert.Same(original, _shell.Project.Recording);
        Assert.Null(_shell.Project.ReferenceAssetId);
        Assert.Single(_shell.Project.Assets);
        Assert.Single(Directory.GetFiles(At("Assets/Tracks")));
        Assert.False(_shell.HasUnsavedProject);
        Assert.False(_shell.IsBusy);
    }
}
