using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class AtomicSaveTests : IDisposable, IPreviewService, IExportService
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Atomic save ");
    private readonly ResourceLimits _limits = new(new AppSettings());
    private string PathToProject => Path.Combine(_temp.FullName, "Trip.vmsproj");
    private string Pending => PathToProject + ".0123456789abcdef0123456789abcdef.pending";
    public bool CanRenderPreview => false;
    public bool CanExport => false;
    public void Dispose() => _temp.Delete(true);

    private MainWindowViewModel CreateShell(ProjectStorage storage)
    {
        var shell = new MainWindowViewModel(storage, this, this, new LocalSettingsStore(_temp.FullName),
            new VideoToolProbe());
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "North" }, () => false));
        return shell;
    }

    [Fact]
    public async Task SaveBeforeCloseCannotDiscardAnEditMadeDuringPublication()
    {
        MainWindowViewModel? active = null;
        using var shell = CreateShell(new ProjectStorage(_ =>
            active!.Project!.Theme.SetOverrides(new() { RouteWidthPixels = 12 })));
        active = shell;
        var prompt = new ProjectPrompt(() => UnsavedChoice.Save, () => PathToProject);
        Assert.False(await shell.ConfirmReplacementAsync(prompt));
        Assert.True(shell.HasUnsavedProject);
        Assert.Equal(12, shell.Project!.Theme.Current.RouteWidthPixels);
        shell.Undo();
        Assert.False(shell.HasUnsavedProject);
        shell.Redo();
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.ConfirmReplacementAsync(prompt));
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public async Task SuccessfulEditsOnlyMarkTheActiveProjectDirty()
    {
        using var shell = CreateShell(new());
        var project = shell.Project!;
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        project.Theme.SetOverrides(project.Theme.Overrides);
        Assert.False(shell.HasUnsavedProject);
        var source = CommercialUseTests.Sample();
        project.Sources.Register(source);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        Assert.Throws<ArgumentException>(() => project.Sources.Register(source));
        ExportLayer[] layers = [new(new LayerSource("Map", source.Id, true), CommercialUseTests.Digest)];
        project.CommercialUse.ReviewVisible(project.Sources, layers, _ => ReviewDecision.Cancel);
        Assert.False(shell.HasUnsavedProject);
        project.CommercialUse.ReviewVisible(project.Sources, layers, _ => ReviewDecision.ConfirmCommercialVideoRights);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        using var files = new ProjectAssets(_temp.FullName);
        await new ManagedAssetStore(project, files, _limits).CopyGpxAsync(new MemoryStream([1, 2]), source.Id);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.OpenProjectAsync(PathToProject, () => true));
        project.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public async Task SaveBeforeReopeningSameFileUsesNewSnapshot()
    {
        using var shell = CreateShell(new());
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        var original = shell.Project!;
        original.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        Assert.True(shell.HasUnsavedProject);
        Assert.False(await shell.OpenProjectAsync(PathToProject, new ProjectPrompt(() => UnsavedChoice.Cancel, () => null)));
        Assert.Same(original, shell.Project);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.OpenProjectAsync(PathToProject, new ProjectPrompt(() => UnsavedChoice.Save, () => null)));
        Assert.NotSame(original, shell.Project);
        Assert.Equal(12, shell.Project!.Theme.Current.RouteWidthPixels);
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public async Task NewProjectWaitsForSaveAndHonoursCancellationAndFailure()
    {
        using var shell = CreateShell(new());
        var original = shell.Project;
        var draft = new NewProjectViewModel { Name = "Next", Title = "Trip", Region = "East" };
        var save = new ProjectPrompt(() => UnsavedChoice.Save, () => null);
        Assert.False(await shell.CreateProjectAsync(draft, save));
        Assert.False(await shell.CreateProjectAsync(draft, save with { ChooseDestination = () => "invalid" }));
        Assert.Same(original, shell.Project);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(await shell.CreateProjectAsync(draft, save with { ChooseDestination = () => PathToProject }));
        Assert.Equal("Next", shell.Project!.Name);
        Assert.True(shell.HasUnsavedProject);
        Assert.Null(shell.ProjectPath);
        Assert.Equal(original!.ProjectId, (await new ProjectStorage().OpenAsync(PathToProject, _limits)).Project.ProjectId);
        Assert.True(await shell.ConfirmReplacementAsync(new ProjectPrompt(() => UnsavedChoice.Discard, () => null)));
        Assert.True(shell.HasUnsavedProject);
    }

    [Theory]
    [InlineData("interrupt")]
    [InlineData("disk-full")]
    [InlineData("denied")]
    [InlineData("truncated")]
    [InlineData("changed-json")]
    public async Task FailedPublicationPreservesLastGoodSaveAndEdits(string fault)
    {
        bool fail = false;
        var storage = new ProjectStorage(output =>
        {
            if (!fail) return;
            Assert.Equal(_temp.FullName, Path.GetDirectoryName(output.Name));
            Assert.EndsWith(".pending", output.Name);
            switch (fault)
            {
                case "interrupt":
                    // Reproduce the bytes left by an exit after writing but before the rename.
                    output.Flush(true);
                    output.Position = 0;
                    using (var copy = File.Create(Pending))
                        output.CopyTo(copy);
                    throw new IOException("Simulated interruption");
                case "disk-full":
                    throw new IOException("Simulated disk full", unchecked((int)0x80070070));
                case "denied":
                    throw new UnauthorizedAccessException();
                case "changed-json":
                    output.Position = 0;
                    using (var reader = new StreamReader(output, leaveOpen: true))
                    {
                        string json = reader.ReadToEnd();
                        int index = json.IndexOf("Trip", StringComparison.Ordinal);
                        Assert.True(index >= 0);
                        output.Position = index;
                        output.WriteByte((byte)'G');
                    }
                    break;
                case "truncated":
                    output.SetLength(output.Length / 2);
                    break;
            }
        });
        var shell = CreateShell(storage);
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        var original = await File.ReadAllBytesAsync(PathToProject);
        shell.Project!.Theme.SetOverrides(new() { RouteWidthPixels = 11.5f });
        fail = true;
        Assert.False(await shell.SaveProjectAsync(PathToProject));
        Assert.False(shell.IsSaving);
        if (fault == "disk-full") Assert.Contains("disk space", shell.SaveStatus);
        if (fault == "denied") Assert.Contains("permissions", shell.SaveStatus);
        Assert.True(shell.HasUnsavedProject);
        Assert.Equal(11.5f, shell.Project.Theme.Current.RouteWidthPixels);
        Assert.Equal(original, await File.ReadAllBytesAsync(PathToProject));
        using var saved = JsonDocument.Parse(original);
        Assert.Equal("Trip", saved.RootElement.GetProperty("Name").GetString());

        if (fault == "interrupt")
        {
            var pending = await File.ReadAllBytesAsync(Pending);
            fail = false;
            var result = await shell.RecoverProjectAsync(Pending);
            var recovered = Assert.Single(Directory.GetFiles(_temp.FullName, "Recovered-*.vmsproj"));
            Assert.Contains(recovered, result);
            Assert.Equal(pending, await File.ReadAllBytesAsync(recovered));
            Assert.Equal(pending, await File.ReadAllBytesAsync(Pending));
            Assert.Equal(original, await File.ReadAllBytesAsync(PathToProject));
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(PathToProject, shell.ProjectPath);
            using var recoveredJson = JsonDocument.Parse(pending);
            Assert.Equal(11.5f, recoveredJson.RootElement.GetProperty("Theme")
                .Deserialize<ProjectTheme>()!.Current.RouteWidthPixels);
        }
        else
            Assert.Single(_temp.GetFiles());

        fail = false;
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public async Task RealReplacementDenialLeavesOriginalAndCleansStage()
    {
        var shell = CreateShell(new());
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        var original = await File.ReadAllBytesAsync(PathToProject);
        shell.Project!.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        using (File.Open(PathToProject, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(await shell.SaveProjectAsync(PathToProject));
        Assert.Equal(original, await File.ReadAllBytesAsync(PathToProject));
        Assert.True(shell.HasUnsavedProject);
        Assert.Single(_temp.GetFiles());
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("version")]
    [InlineData("missing")]
    [InlineData("changed")]
    public async Task InvalidRecoveryCannotReplaceOrPublish(string fault)
    {
        var shell = CreateShell(new());
        var project = shell.Project!;
        var source = CommercialUseTests.Sample();
        project.Sources.Register(source);
        using var files = new ProjectAssets(_temp.FullName);
        var assets = new ManagedAssetStore(project, files, _limits);
        var asset = await assets.CopyGpxAsync(new MemoryStream([1, 2]), source.Id);
        Assert.True(await shell.SaveProjectAsync(PathToProject));
        var original = await File.ReadAllTextAsync(PathToProject);
        string content = original;
        string assetPath = Path.Combine(_temp.FullName, asset.RelativePath);
        switch (fault)
        {
            case "broken": content = original[..^1]; break;
            case "version":
                var node = JsonNode.Parse(original)!;
                node["Version"] = 99;
                content = node.ToJsonString();
                break;
            case "missing": File.Delete(assetPath); break;
            case "changed": await File.WriteAllBytesAsync(assetPath, [2, 1]); break;
        }
        await File.WriteAllTextAsync(Pending, content);
        Assert.Contains("failed", await shell.RecoverProjectAsync(Pending));
        Assert.Equal(original, await File.ReadAllTextAsync(PathToProject));
        Assert.Equal(content, await File.ReadAllTextAsync(Pending));
        Assert.Equal(2, _temp.GetFiles().Length);
        Assert.Same(project, shell.Project);
    }
}
