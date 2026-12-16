using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ProjectStorageTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Project save ");
    private readonly ResourceLimits _limits = new(new AppSettings(ProjectMiB: 1));
    private readonly ProjectStorage _storage = new();
    private readonly AdventureProject _project = new("Québec", AdventureActivity.Canoeing, "River", "North",
        new DateOnly(2026, 7, 2), new ProjectGrid(18, Hemisphere.North));
    private string Folder => Directory.CreateDirectory(Path.Combine(_temp.FullName, "Original")).FullName;
    private string Destination => Path.Combine(Folder, "loop.vmsproj");
    public void Dispose() => _temp.Delete(true);

    [Fact]
    public async Task PortableDocumentPreservesMetadataThemeGridSourcesAssetsAndReviews()
    {
        var source = CommercialUseTests.Sample();
        _project.Sources.Register(source);
        _project.Theme.SetOverrides(_project.Theme.Overrides with { RouteWidthPixels = 3.75f });
        byte[] content = "map bytes"u8.ToArray();
        string sha = Convert.ToHexString(SHA256.HashData(content));
        using (var files = new ProjectAssets(Folder))
        {
            var store = new ManagedAssetStore(_project, files, _limits);
            await store.CopyApprovedMapAsync(new MemoryStream(content), source.Id, sha);
        }
        _project.CommercialUse.ReviewVisible(_project.Sources,
            [new(new LayerSource("Water", source.Id, true), sha)], _ => ReviewDecision.ConfirmCommercialVideoRights);

        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            await _storage.SaveAsync(_project, Destination, _limits);
        }
        finally { CultureInfo.CurrentCulture = culture; }

        string moved = Path.Combine(_temp.FullName, "Moved");
        Directory.Move(Folder, moved);
        string text = await File.ReadAllTextAsync(Path.Combine(moved, "loop.vmsproj"));
        Assert.DoesNotContain(_temp.Name, text);
        Assert.DoesNotContain("FFmpegPath", text);
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        Assert.Equal(2, root.GetProperty("Version").GetInt32());
        Assert.Equal(_project.ProjectId, root.GetProperty("ProjectId").GetGuid());
        Assert.Equal("Québec", root.GetProperty("Name").GetString());
        Assert.Equal("Canoeing", root.GetProperty("Activity").GetString());
        Assert.Equal("River", root.GetProperty("Title").GetString());
        Assert.Equal("North", root.GetProperty("Region").GetString());
        Assert.Equal("2026-07-02", root.GetProperty("Date").GetString());
        Assert.Equal(_project.Grid, root.GetProperty("Grid").Deserialize<ProjectGrid>());
        Assert.Empty(root.GetProperty("RouteSegments").EnumerateArray());
        Assert.Equal(_project.Theme.Current, root.GetProperty("Theme").Deserialize<ProjectTheme>()!.Current);
        Assert.Equal(source, root.GetProperty("Sources")[0].Deserialize<MapSource>());
        Assert.Equal(_project.CommercialUse.Approvals.Single(),
            root.GetProperty("Approvals")[0].Deserialize<CommercialUseApproval>());
        var asset = root.GetProperty("Assets")[0].Deserialize<ProjectAsset>()!;
        Assert.Equal(_project.Assets[asset.Id], asset);
        using var movedFiles = new ProjectAssets(moved);
        await using var stream = movedFiles.OpenRead(asset.RelativePath);
        Assert.Equal(sha, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
    }

    [Fact]
    public async Task RefusesExistingAndExternallyChangedFiles()
    {
        var saved = await _storage.SaveAsync(_project, Destination, _limits);
        await Assert.ThrowsAsync<IOException>(() => _storage.SaveAsync(_project, Destination, _limits));
        await File.WriteAllTextAsync(Destination, "external");
        await Assert.ThrowsAsync<ProjectConflictException>(() => _storage.SaveAsync(_project, Destination, _limits, saved));
        Assert.Equal("external", await File.ReadAllTextAsync(Destination));
        Assert.Single(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task SizeFailureCancellationAndMissingAssetsLeaveSavedBytesUntouched()
    {
        var saved = await _storage.SaveAsync(_project, Destination, _limits);
        byte[] original = await File.ReadAllBytesAsync(Destination);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _storage.SaveAsync(_project, Destination, _limits, saved, new CancellationToken(true)));
        var huge = new AdventureProject("Large", AdventureActivity.Hiking, new string('x', 1024 * 1024), "Test");
        await Assert.ThrowsAsync<InvalidDataException>(() => _storage.SaveAsync(huge, Destination, _limits, saved));
        var source = CommercialUseTests.Sample();
        _project.Sources.Register(source);
        _project.RegisterAsset(new(Guid.NewGuid(), AssetKind.Map, source.Id, "Assets/missing.bin", 10,
            CommercialUseTests.Digest));
        await Assert.ThrowsAsync<IOException>(() => _storage.SaveAsync(_project, Destination, _limits, saved));
        Assert.Equal(original, await File.ReadAllBytesAsync(Destination));
        Assert.Single(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task SecondWindowCanDeclineOrInspectThenReopenAfterWriterCloses()
    {
        using var owner = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        using var other = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        var draft = new NewProjectViewModel { Name = "Trip", Title = "Loop", Region = "West" };
        Assert.True(owner.CreateProject(draft, () => false));
        Assert.True(await owner.SaveProjectAsync(Destination));
        Assert.True(await owner.OpenProjectAsync(Destination, () => false));
        Assert.False(owner.IsReadOnly);

        Assert.True(other.CreateProject(draft, () => false));
        var original = other.Project;
        Assert.False(await other.OpenProjectAsync(Destination, () => throw new Exception("Discard"), confirmReadOnly: () => false));
        Assert.Same(original, other.Project);
        Assert.True(await other.OpenProjectAsync(Destination.ToUpperInvariant(), () => true, confirmReadOnly: () => true));
        Assert.True(other.IsReadOnly);
        Assert.Contains("Read-only", other.SaveStatus);
        Assert.False(await other.SaveProjectAsync(Destination));
        Assert.True(await owner.SaveProjectAsync(Destination));
        owner.Dispose();
        Assert.False(await other.SaveProjectAsync(Destination));
        Assert.True(await other.OpenProjectAsync(Destination, () => false));
        Assert.False(other.IsReadOnly);
        Assert.True(await other.SaveProjectAsync(Destination), other.SaveStatus);
        Assert.True(other.CreateProject(draft, () => false));
        using var released = _storage.TryAcquireWriter(Destination);
        Assert.NotNull(released);
    }

    [Fact]
    public async Task DeclinedReplacementReleasesCandidateAndRetainsCurrentWriter()
    {
        await _storage.SaveAsync(_project, Destination, _limits);
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(Destination, () => false));
        var timestamp = File.GetLastWriteTimeUtc(Destination);
        var json = await File.ReadAllTextAsync(Destination);
        var changed = json.Replace("River", "Creek");
        Assert.NotEqual(json, changed);
        await File.WriteAllTextAsync(Destination, changed);
        File.SetLastWriteTimeUtc(Destination, timestamp);
        Assert.False(await shell.SaveProjectAsync(Destination));
        Assert.Contains("changed on disk", shell.SaveStatus);
        Assert.Equal(changed, await File.ReadAllTextAsync(Destination));
        var second = Path.Combine(Folder, "second.vmsproj");
        await _storage.SaveAsync(_project, second, _limits);
        Assert.False(await shell.OpenProjectAsync(second, () => false));
        Assert.True(shell.HasUnsavedProject);
        Assert.Null(_storage.TryAcquireWriter(Destination));
        using var released = _storage.TryAcquireWriter(second);
        Assert.NotNull(released);
    }

    [Fact]
    public async Task FailedRepeatSaveRetainsTheActiveProjectAndDiscardPrompt()
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        var draft = new NewProjectViewModel { Name = "Trip", Title = "Loop", Region = "West" };
        Assert.True(shell.CreateProject(draft, () => false));
        Assert.True(await shell.SaveProjectAsync(Destination));
        var project = shell.Project!;
        project.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        await File.WriteAllTextAsync(Destination, "changed elsewhere");
        Assert.False(await shell.SaveProjectAsync(Destination));
        Assert.True(shell.HasUnsavedProject);
        Assert.False(shell.CreateProject(draft, () => false));
        Assert.Same(project, shell.Project);
        Assert.Equal(12, shell.Project!.Theme.Current.RouteWidthPixels);
        Assert.Equal("changed elsewhere", await File.ReadAllTextAsync(Destination));
    }

    [Fact]
    public async Task ShellReportsOnlySuccessfulSavesAndResetsDestinationForNewProjects()
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        var draft = new NewProjectViewModel { Name = "Trip", Title = "Loop", Region = "West" };
        Assert.False(await shell.SaveProjectAsync(Destination));
        Assert.True(shell.CreateProject(draft, () => false));
        Assert.False(await shell.SaveProjectAsync(Destination + ".txt"));
        Assert.True(shell.HasUnsavedProject);
        Assert.Null(shell.ProjectPath);
        Assert.True(await shell.SaveProjectAsync(Destination), shell.SaveStatus);
        Assert.Equal(Destination, shell.ProjectPath);
        Assert.False(shell.HasUnsavedProject);
        Assert.False(shell.IsSaving);
        shell.Project!.Theme.SetOverrides(new() { StarSizePixels = 27 });
        Assert.True(await shell.SaveProjectAsync(Destination), shell.SaveStatus);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Destination));
        Assert.Equal(27, json.RootElement.GetProperty("Theme").Deserialize<ProjectTheme>()!.Current.StarSizePixels);
        Assert.True(shell.CreateProject(draft, () => false));
        Assert.True(shell.HasUnsavedProject);
        Assert.Null(shell.ProjectPath);
    }
}
