using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Views;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class AssetVerificationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Asset checks ");
    private readonly AdventureProject _project = new("Trip", AdventureActivity.Hiking, "Trail", "North");
    private readonly ResourceLimits _limits = new(new AppSettings());
    private readonly MapSource _track = CommercialUseTests.Sample() with { Origin = SourceOrigin.UserRecording };
    private readonly MapSource _atlas = CommercialUseTests.Sample() with { Provider = "Test atlas" };
    private readonly ProjectAssets _files;
    private readonly ManagedAssetStore _store;
    private string Document => Path.Combine(_folder.FullName, "trip.vmsproj");
    private string Location(ProjectAsset asset) => Path.Combine(_folder.FullName, asset.RelativePath);
    private static readonly byte[] MapBytes = "map pixels"u8.ToArray();

    public AssetVerificationTests()
    {
        _project.Sources.Register(_track);
        _project.Sources.Register(_atlas);
        _files = new ProjectAssets(_folder.FullName);
        _store = new ManagedAssetStore(_project, _files, _limits);
    }

    public void Dispose()
    {
        _files.Dispose();
        _folder.Delete(true);
    }

    private Task<ProjectAsset> MapAsync() =>
        _store.CopyApprovedMapAsync(new MemoryStream(MapBytes), _atlas.Id, Convert.ToHexString(SHA256.HashData(MapBytes)));

    [Fact]
    public async Task OpenReportsAllProblemsRetainsMetadataAndAllowsHealthyReads()
    {
        var missing = await _store.CopyGpxAsync(new MemoryStream("recording"u8.ToArray()), _track.Id);
        var changed = await MapAsync();
        var locked = await MapAsync();
        var good = await MapAsync();
        await new ProjectStorage().SaveAsync(_project, Document, _limits);
        File.Delete(Location(missing));
        await File.WriteAllBytesAsync(Location(changed), new byte[MapBytes.Length]);
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        using (File.Open(Location(locked), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(await shell.OpenProjectAsync(Document, () => false), shell.OpenError);
            Assert.Equal(4, shell.Project!.Assets.Count);
            Assert.Equal(3, shell.AssetIssues.Length);
            var byAsset = shell.AssetIssues.ToDictionary(problem => problem.Asset.Id);
            Assert.Equal(AssetProblem.Missing, byAsset[missing.Id].Problem);
            Assert.Contains("GPX", byAsset[missing.Id].LayerName);
            Assert.Contains("Restore", byAsset[missing.Id].Guidance);
            Assert.Equal(AssetProblem.Changed, byAsset[changed.Id].Problem);
            Assert.Contains("Test atlas", byAsset[changed.Id].LayerName);
            Assert.Equal(AssetProblem.Unreadable, byAsset[locked.Id].Problem);
            Assert.Contains("permissions", byAsset[locked.Id].Guidance);
            Assert.DoesNotContain(good.Id, byAsset.Keys);

            var reader = new ManagedAssetStore(shell.Project, _files, _limits);
            await using var verified = await reader.OpenVerifiedAsync(good.Id);
            Assert.Equal(MapBytes[0], verified.ReadByte());
            Assert.False(await shell.OpenProjectAsync(Document + ".invalid", () => false));
            Assert.Equal(3, shell.AssetIssues.Length);
        }

        await File.WriteAllBytesAsync(Location(missing), "recording"u8.ToArray());
        await File.WriteAllBytesAsync(Location(changed), MapBytes);
        Assert.True(await shell.OpenProjectAsync(Document, () => false));
        Assert.Empty(shell.AssetIssues);
    }

    [Fact]
    public async Task SummaryDisplaysMissingAssetAndClearsItForANewProject()
    {
        var asset = await MapAsync();
        await new ProjectStorage().SaveAsync(_project, Document, _limits);
        File.Delete(Location(asset));
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(Document, () => false));
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var window = new MainWindow(shell);
                try
                {
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var warnings = Assert.IsType<ItemsControl>(window.FindName("AssetWarnings"));
                    var item = Assert.IsType<AssetIssue>(Assert.Single(warnings.Items.Cast<object>()));
                    Assert.Equal(asset.RelativePath, item.Asset.RelativePath);
                    Assert.Equal(AssetProblem.Missing, item.Problem);
                    Assert.True(shell.CreateProject(new() { Name = "New", Title = "Lake", Region = "North" }, () => false));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Empty(warnings.Items);
                }
                finally { window.Close(); }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(failure);
    }

    [Fact]
    public async Task RechecksContentAtUseAndRequiresExplicitOptionalExclusion()
    {
        var route = await _store.CopyGpxAsync(new MemoryStream([1, 2, 3]), _track.Id);
        var map = await MapAsync();
        var required = new AssetLayer(route.Id, "Recorded track");
        var water = new AssetLayer(map.Id, "Water", IsOptional: true);
        var terrain = water with { LayerName = "Terrain" };
        var ok = await _store.CheckLayersAsync([required, water]);
        Assert.Equal(2, ok.GetVerifiedLayers().Length);

        await File.WriteAllBytesAsync(Location(map), [0]);
        var blocked = await _store.CheckLayersAsync([required, water, terrain]);
        Assert.False(blocked.CanProceed);
        Assert.Equal(new[] { "Water", "Terrain" }, blocked.Issues.Select(i => i.LayerName));
        Assert.Throws<InvalidDataException>(() => blocked.GetVerifiedLayers());
        Assert.Throws<InvalidDataException>(() => LicenceReviewWindow.ReviewVisible(null!, _project, blocked));
        await Assert.ThrowsAsync<InvalidDataException>(() => _store.OpenVerifiedAsync(map.Id));

        var allowed = await _store.CheckLayersAsync([required, water with { IsVisible = false }]);
        var layer = Assert.Single(allowed.GetVerifiedLayers());
        Assert.Equal(route.SourceId, layer.Layer.SourceId);
        Assert.Equal(route.Sha256, layer.ContentSha256);
        var credits = LicenceReviewWindow.ReviewVisible(null!, _project, allowed)!;
        Assert.Equal(layer, Assert.Single(credits.Layers));
        var staged = await credits.StageAsync(Path.Combine(_folder.FullName, "intro.mp4"));
        Assert.DoesNotContain(_atlas.Provider, await File.ReadAllTextAsync(staged.Text));
        Assert.DoesNotContain(_atlas.Provider, await File.ReadAllTextAsync(staged.Json));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _store.CheckLayersAsync([required with { IsVisible = false }]));
        await File.WriteAllBytesAsync(Location(map), MapBytes);
        Assert.True((await _store.CheckLayersAsync([required, water])).CanProceed);
    }

    [Fact]
    public async Task VerificationHonorsCancellationAndCurrentFileBudget()
    {
        var asset = await _store.CopyGpxAsync(new MemoryStream(new byte[ResourceLimits.BytesPerMiB + 1]), _track.Id);
        await new ProjectStorage().SaveAsync(_project, Document, _limits);
        var low = new ResourceLimits(new AppSettings(GpxMiB: 1));
        var opened = await new ProjectStorage().OpenAsync(Document, low);
        var issue = Assert.Single(opened.AssetIssues);
        Assert.Equal(AssetProblem.SizeLimit, issue.Problem);
        Assert.Equal(asset.Id, issue.Asset.Id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _store.CheckLayersAsync([new(asset.Id, "Recorded track")], new CancellationToken(true)));
    }
}
