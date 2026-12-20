using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ErrorHandlingTests : IDisposable, IPreviewService, IExportService, IVideoToolProbe
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Failure tests ");
    private string At(string name) => Path.Combine(_folder.FullName, name);
    private static readonly ExportPrompts Prompts = new(_ => throw new InvalidOperationException(),
        _ => true, (_, _) => throw new InvalidOperationException("Unexpected overwrite prompt."));
    public bool CanRenderPreview => true;
    public bool CanExport => false;
    public void Dispose() => _folder.Delete(true);

    public Task<VideoTools> CheckAsync(string encoder, string inspector, CancellationToken token) =>
        Task.FromResult(new VideoTools(new("7", null), new("7", null)));

    private MainWindowViewModel CreateShell(IDiagnosticLog? log = null)
    {
        string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var settings = new AppSettings(shell, shell);
        var coordinator = new ExportCoordinator(() => settings, WindowsPng.EncodeAsync,
            _ => (new FFmpegEncoder(shell, start =>
            {
                start.ArgumentList.Clear();
                foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command",
                    "[Console]::Error.Write('private-route -75.1234'); [Console]::OpenStandardInput().CopyTo([IO.Stream]::Null); exit 9" })
                    start.ArgumentList.Add(arg);
            }, this), new VideoOutputValidator(settings, this, null)));
        return new(new ProjectStorage(), this, this, new LocalSettingsStore(_folder.FullName), this,
            new RecordingImporter(), log ?? new LocalDiagnosticLog(_folder.FullName), new Direct2DFrameRenderer(), coordinator);
    }

    private async Task<AdventureProject> OpenAsync(MainWindowViewModel shell)
    {
        var trip = new AdventureProject("private-route", AdventureActivity.Hiking, "Trail", "North")
        {
            RouteSegments = [[new(-75.1234, 46), new(-75.12, 46)]]
        };
        trip.SetIntroDuration(0.2m);
        await new ProjectStorage().SaveAsync(trip, At("Trip.vmsproj"), new ResourceLimits(new()));
        Assert.True(await shell.OpenProjectAsync(At("Trip.vmsproj"), () => false), shell.OpenError);
        return shell.Project!;
    }

    private void CheckLog(string message, string kind)
    {
        string line = File.ReadLines(At("studio.jsonl")).Last();
        using var json = JsonDocument.Parse(line);
        Assert.Equal(kind + "Failed", json.RootElement.GetProperty("eventName").GetString());
        string id = json.RootElement.GetProperty("id").GetString()!;
        Assert.StartsWith($"VMS-{kind.ToUpperInvariant()}-", id);
        Assert.Contains(id, message);
        Assert.DoesNotContain("private-route", line);
        Assert.DoesNotContain("-75.1234", line);
        Assert.DoesNotContain(_folder.Name, line);
    }

    [Fact(Timeout = 30000)]
    public async Task FailedEncoderKeepsEditsAndPreviousOutputAndAllowsRetryAndSave()
    {
        using var shell = CreateShell();
        var project = await OpenAsync(shell);
        project.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        var draft = shell.CreateExport();
        draft.Selected = draft.Choices.Single(c => c.IsVideo);
        var previous = File.ReadAllBytes(At("Trip.vmsproj"));
        string path = At("private-route.mp4");
        string[] files = [path, path + ".credits.txt", path + ".credits.json", path + ".manifest.json"];
        foreach (string file in files) File.WriteAllText(file, "original");
        Assert.False(await draft.ExportAsync(path, Prompts));
        Assert.Contains("FFmpeg", draft.Status);
        Assert.Contains("exit 9", draft.Status);
        Assert.DoesNotContain("private-route", draft.Status);
        CheckLog(draft.Status, "Export");
        Assert.Equal(ExportStage.Failed, draft.Progress!.Read().Stage);
        Assert.True(draft.Ready);
        Assert.Empty(_folder.GetDirectories(".vms-*.pending"));
        foreach (string file in files) Assert.Equal("original", File.ReadAllText(file));
        Assert.Same(project, shell.Project);
        Assert.Equal(12, project.Theme.Current.RouteWidthPixels);
        Assert.True(shell.HasUnsavedProject);
        Assert.False(shell.IsBusy);
        Assert.False(shell.IsReadOnly);
        Assert.Equal(previous, File.ReadAllBytes(At("Trip.vmsproj")));
        draft.Selected = draft.Choices.Single(c => c.IsIntro);
        draft.Frame = "-1";
        Assert.False(await draft.ExportAsync(At("retry.png"), Prompts));
        Assert.Contains("Frame number", draft.Status);
        CheckLog(draft.Status, "Export");
        draft.Frame = "0";
        Assert.True(await draft.ExportAsync(At("retry.png"), Prompts), draft.Status);
        Assert.Equal(2, File.ReadLines(At("studio.jsonl")).Count());
        shell.DurationText = "10";
        shell.ApplyOutput();
        Assert.Equal(10m, project.Intro.Seconds);
        Assert.True(await shell.SaveProjectAsync(At("Trip.vmsproj")), shell.SaveStatus);
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public async Task BadLayerInputsKeepPreviewDraftAndEditingAvailable()
    {
        using var shell = CreateShell();
        var project = await OpenAsync(shell);
        var preview = shell.WorkspacePreview;
        foreach (bool reference in new[] { false, true })
        {
            var draft = new MapImportViewModel(At("private-route"), null, reference) { Provider = "Trail" };
            Assert.False(await shell.TryImportMapAsync(draft, default));
            Assert.Equal("Trail", draft.Provider);
            Assert.Contains("permission", draft.Error);
            CheckLog(draft.Error, "Import");
            Assert.Same(preview, shell.WorkspacePreview);
            Assert.False(shell.IsBusy);
        }
        using var viewport = shell.CreateViewport();
        await viewport.ResizeAsync(new(256, 128));
        await viewport.LoadAsync();
        File.WriteAllText(At("private-route.svg"), "<svg>");
        await viewport.ImportIconAsync(At("private-route.svg"), new(false, "Test", "Mine", "Credit", "Preview"));
        Assert.NotNull(viewport.MarkerError);
        CheckLog(viewport.MarkerError, "Import");
        Assert.True(viewport.CanEditStroke);
        Assert.Empty(project.Assets);
        Assert.False(shell.HasUnsavedProject);
        Assert.Equal(3, File.ReadLines(At("studio.jsonl")).Count());
    }

    [Fact]
    public async Task CanceledAndDeclinedJobsLeaveNoErrorRecords()
    {
        using var shell = CreateShell();
        await OpenAsync(shell);
        var model = shell.CreateExport();
        string output = At("existing.png");
        File.WriteAllText(output, "previous");
        foreach (bool cancel in new[] { false, true })
        {
            Assert.False(await model.ExportAsync(output, Prompts with
            {
                ConfirmOverwrite = (_, _) =>
                {
                    if (cancel) model.Progress!.RequestCancel();
                    return Task.FromResult(false);
                }
            }));
            Assert.True(model.Ready);
            Assert.DoesNotContain("failed", model.Status);
            Assert.Equal("previous", File.ReadAllText(output));
            Assert.False(File.Exists(At("studio.jsonl")));
        }
    }

    [Fact]
    public async Task UnavailableLogDoesNotReplaceTheOriginalGuidance()
    {
        File.WriteAllText(At("blocked"), "file");
        using var shell = CreateShell(new LocalDiagnosticLog(At("blocked")));
        await OpenAsync(shell);
        var model = shell.CreateExport();
        model.Frame = "bad";
        Assert.False(await model.ExportAsync(At("frame.png"), Prompts));
        Assert.Contains("Frame number", model.Status);
        Assert.Contains("Local log unavailable", model.Status);
        Assert.Contains("VMS-EXPORT-", model.Status);
        Assert.True(model.Ready);
        Assert.False(File.Exists(At("frame.png")));
    }
}
