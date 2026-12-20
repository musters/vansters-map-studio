using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class OfflineMapTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Offline map ");
    private static readonly FrameSize Size = new(960, 720);
    private static readonly RasterExtent Edges = new(32610, 765014.641, 3806714.134, 766934.641, 3805274.134);
    private const string World = "2\n0\n0\n-2\n765015.641\n3806713.134\n";
    private readonly AdventureProject _project = new("Map", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-120.11, 34.36), new(-120.108, 34.36116666)]]
    };
    private string At(string name) => Path.Combine(_folder.FullName, name);
    public void Dispose() => _folder.Delete(true);

    private string Png()
    {
        var bytes = new byte[Size.ByteCount];
        foreach (var point in ReferenceData.Raster)
        {
            int offset = (int)point.Y * Size.Stride + (int)point.X * 4;
            bytes[offset + 1] = bytes[offset + 3] = 255;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Size.Width, Size.Height, 144, 144,
            PixelFormats.Bgra32, null, bytes, Size.Stride)));
        string path = At("private.png");
        using var output = File.Create(path);
        encoder.Save(output);
        return path;
    }

    private MapImportViewModel Draft(string path) => new(path, 32610)
    {
        Epsg = "32610", West = Edges.West.ToString(), North = Edges.North.ToString(),
        East = Edges.East.ToString(), South = Edges.South.ToString(), Provider = "Synthetic",
        Licence = "Fixture", Version = "1", Credit = "Test map", Permitted = "Preview",
        Url = "https://example.org/cartography", Approved = true
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothPlacementsSurviveReopenAndAlignWithIndependentRouteAndPixelControls(bool sidecar)
    {
        string path = At("Trip.vmsproj");
        await new ProjectStorage().SaveAsync(_project, path, new ResourceLimits(new()));
        using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        string png = Png();
        var draft = Draft(png);
        if (sidecar)
        {
            draft.WorldPath = At("map.pngw");
            File.WriteAllText(draft.WorldPath, World);
        }
        await shell.ImportMapAsync(draft, default);
        var asset = Assert.Single(shell.WorkspaceAssets);
        Assert.Equal(AssetKind.Map, asset.Kind);
        Assert.Equal(File.ReadAllBytes(png), File.ReadAllBytes(At(asset.RelativePath)));
        Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
        Assert.DoesNotContain("private.png", File.ReadAllText(path));
        File.Delete(png);
        if (sidecar) File.Delete(draft.WorldPath);
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        var project = shell.Project!;
        var selection = Assert.IsType<OfflineMap>(project.BaseMap);
        Assert.Equal(Edges, selection.Extent);
        Assert.Equal(new ProjectGrid(10, Hemisphere.North), project.Grid);
        Assert.Equal("Test map", project.Sources.Find(asset.SourceId)!.Attribution);
        Assert.Equal("Test map", SourceCredits.Capture(project).Terrain);
        using (var reader = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel())
        {
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true), reader.OpenError);
            Assert.False(reader.CanManageMap);
            reader.ToggleMap();
            Assert.True(reader.Project!.Layers.Terrain.Visible);
        }
        var store = new OfflineMapStore(project, _folder.FullName, new ResourceLimits(new()));
        var raster = await store.LoadAsync(selection, default);
        var projection = new ProjectProjection(project.Grid!);
        var camera = new FrameCamera(new(765974.641, 3805994.134), 2);
        var transform = new FrameTransform(camera, Size);
        var position = transform.WorldToScreen(projection.Project(project.RouteSegments[0][1]));
        Assert.True(Accuracy.Within(480.5, position.X, Accuracy.AlignmentPixels));
        Assert.True(Accuracy.Within(360.5, position.Y, Accuracy.AlignmentPixels));
        var theme = project.Theme.Current;
        var map = RouteOnlyMap.Prepare(new RouteGeometry(project), projection, theme, project.Layers)
            .WithBaseMap(raster).WithStyle(theme with { RouteWidthPixels = 11 }, project.Layers);
        Assert.Same(raster, Assert.Single(map.Scene.Layers.OfType<MapRaster>()));
        var exportProject = project.CopyForRendering();
        Assert.True(await ExportSnapshot.RunAsync(exportProject, _folder.FullName, new ResourceLimits(new()), null,
            _ => ReviewDecision.ConfirmCommercialVideoRights, (job, _) =>
            {
                Assert.Throws<IOException>(() => File.Open(At(asset.RelativePath), FileMode.Open, FileAccess.Write).Dispose());
                exportProject.SetLayers(exportProject.Layers with { Terrain = new(false, 100) });
                var frame = job.Evaluate(0);
                var captured = Assert.Single(frame.Scene.Layers.OfType<MapRaster>());
                Assert.True(raster.PremultipliedBgra.AsSpan().SequenceEqual(captured.PremultipliedBgra.AsSpan()));
                Assert.Equal("Test map", Assert.Single(frame.State.Foreground.OfType<AttributionBlock>()).Text);
                Assert.Equal(asset.Sha256, Assert.Single(job.Assets).Sha256);
                return Task.CompletedTask;
            }));
        var pixels = new byte[Size.ByteCount];
        var renderer = new Direct2DFrameRenderer();
        renderer.Render(map.Scene with { Display = project.Layers with { RecordedRoute = new(false, 100) } },
            camera, Size, new(0, []), pixels);
        foreach (var point in ReferenceData.Raster)
            Assert.True(Accuracy.ChannelsMatch([0, 255, 0, 255],
                pixels.AsSpan((int)point.Y * Size.Stride + (int)point.X * 4, 4), Accuracy.RenderChannel));
        renderer.Render(map.Scene, camera, Size, new(0, []), pixels);
        Assert.NotEqual(255, pixels[360 * Size.Stride + 480 * 4 + 1]);
        using var editor = shell.CreateViewport();
        await editor.ResizeAsync(Size);
        await editor.LoadAsync();
        Assert.NotNull(editor.Image);
        editor.DistanceInput = "20";
        await editor.FindDistanceAsync();
        using (var minimap = editor.OpenMinimap(true)!)
        {
            minimap.Opacity = "0";
            minimap.Density = MinimapLabels.None;
            await minimap.PreviewAsync();
            Assert.Null(minimap.Error);
            var crop = new System.Windows.Int32Rect(96, 605, 100, 43);
            var credit = new byte[crop.Width * crop.Height * FrameSize.BytesPerPixel];
            minimap.Preview!.CopyPixels(crop, credit, crop.Width * FrameSize.BytesPerPixel, 0);
            Assert.Contains((byte)255, credit);
        }
        await editor.ResizeAsync(new(32, 24));
        Assert.Null(editor.Image);
        Assert.Contains("Attribution", editor.Status);
        await editor.ResizeAsync(Size);
        Assert.NotNull(editor.Image);
        File.WriteAllBytes(At(asset.RelativePath), [1, 2, 3]);
        using var changed = shell.CreateViewport();
        await changed.ResizeAsync(Size);
        await changed.LoadAsync();
        Assert.Null(changed.Image);
        Assert.Contains("Offline map unavailable", changed.Status);
        shell.ToggleMap();
        using var hidden = shell.CreateViewport();
        await hidden.ResizeAsync(Size);
        await hidden.LoadAsync();
        Assert.NotNull(hidden.Image);
    }

    [Theory]
    [InlineData("1\n1\n0\n-1\n0\n0")]
    [InlineData("1\n0\n0.0001\n-1\n0\n0")]
    [InlineData("1\n0\n0\n1\n0\n0")]
    [InlineData("-1\n0\n0\n-1\n0\n0")]
    [InlineData("1\n0\n0\n-1\nNaN\n0")]
    [InlineData("1\n0\n0\n-1\n0")]
    [InlineData("1\n0\n0\n-1\n0\n0\n7")]
    public void RejectsInvalidWorldFiles(string text) =>
        Assert.Throws<InvalidDataException>(() => RasterExtent.FromWorldFile(32610, text, Size));

    [Fact]
    public async Task ChangedRasterBlocksExportUntilExplicitlyHidden()
    {
        string path = At("Trip.vmsproj");
        await new ProjectStorage().SaveAsync(_project, path, new ResourceLimits(new()));
        using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false));
        await shell.ImportMapAsync(Draft(Png()), default);
        string managed = At(Assert.Single(shell.WorkspaceAssets).RelativePath);
        byte[] pixels = File.ReadAllBytes(managed);
        pixels[^1] ^= 1;
        File.WriteAllBytes(managed, pixels);
        var model = shell.CreateExport();
        var prompts = new ExportPrompts(_ => throw new InvalidOperationException(), _ => true,
            (_, _) => throw new InvalidOperationException());
        string output = At("preview.png");
        Assert.False(await model.ExportAsync(output, prompts));
        Assert.Contains("Offline map", model.Status);
        Assert.Contains("hide", model.Status);
        Assert.Contains("VMS-EXPORT-", model.Status);
        Assert.False(File.Exists(output));
        Assert.True(shell.Project!.Layers.Terrain.Visible);
        shell.ToggleMap();
        var retry = shell.CreateExport();
        Assert.True(await retry.ExportAsync(output, prompts), retry.Status);
        Assert.DoesNotContain("Test map", File.ReadAllText(output + ".credits.txt"));
        Assert.Equal(pixels, File.ReadAllBytes(managed));
    }

    [Fact]
    public async Task InvalidImportsDoNotPublishAssetsOrChangeTheProject()
    {
        string path = At("Trip.vmsproj");
        await new ProjectStorage().SaveAsync(_project, path, new ResourceLimits(new()));
        using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false));
        var original = shell.WorkspacePreview;
        var png = Png();
        var draft = Draft(png);
        draft.Approved = false;
        await Assert.ThrowsAsync<InvalidDataException>(() => shell.ImportMapAsync(draft, default));
        draft.Approved = true;
        draft.Epsg = "4326";
        var error = await Assert.ThrowsAsync<ArgumentException>(() => shell.ImportMapAsync(draft, default));
        Assert.Contains("32610", error.Message);
        draft.Epsg = "32610";
        draft.Url = "file:///private";
        await Assert.ThrowsAsync<ArgumentException>(() => shell.ImportMapAsync(draft, default));
        draft.Url = "";
        draft.West = "765000";
        draft.East = "765050";
        var outside = await Assert.ThrowsAsync<InvalidDataException>(() => shell.ImportMapAsync(draft, default));
        Assert.Contains("misses", outside.Message);
        draft = Draft(png);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shell.ImportMapAsync(draft, new CancellationToken(true)));
        foreach (var settings in new[] { new AppSettings(RasterWidth: 959), new AppSettings(CacheMiB: 1),
            new AppSettings(DecodedImageMiB: 1), new AppSettings(RasterPixels: 691199) })
        {
            var store = new OfflineMapStore(_project, _folder.FullName, new ResourceLimits(settings));
            var source = new MapSource { Id = Guid.NewGuid(), Origin = SourceOrigin.OriginalArtwork,
                Provider = "Test", DatasetVersion = "1", Licence = "Mine", Attribution = "Test",
                PermittedUse = "Preview", AcquiredOn = new(2026, 1, 1) };
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(png, source, _ => Edges, default));
        }
        File.WriteAllBytes(png, File.ReadAllBytes(png)[..^2]);
        await Assert.ThrowsAsync<InvalidDataException>(() => shell.ImportMapAsync(draft, default));
        Assert.False(shell.IsBusy);
        Assert.False(shell.HasUnsavedProject);
        Assert.Same(original, shell.WorkspacePreview);
        Assert.Null(shell.Project!.BaseMap);
        Assert.Empty(shell.Project.Assets);
        Assert.Empty(shell.Project.Sources.Records);
        Assert.False(Directory.Exists(At("Assets")));
    }
}
