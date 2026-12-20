using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Views;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class RecordingReplacementTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Recording replacement ");
    private readonly MainWindowViewModel _shell;
    public RecordingReplacementTests() => _shell = CompositionRoot.CreateLocal(
        Path.Combine(_folder.FullName, "App")).CreateMainWindowViewModel();
    private string ProjectPath => Path.Combine(_folder.FullName, "Trip.vmsproj");
    private string Input => Path.Combine(_folder.FullName, "New.gpx");
    private const string Track = "<trkseg><trkpt lat='46' lon='-75.003'/><trkpt lat='46' lon='-75'/>" +
        "<trkpt lat='46' lon='-74.997'/><trkpt lat='46' lon='-75'/></trkseg>";
    private static string Gpx(string track) =>
        $"<gpx version='1.1' xmlns='http://www.topografix.com/GPX/1/1'><trk>{track}</trk></gpx>";

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(true);
    }

    private async Task<AdventureProject> OpenAsync(bool links = true)
    {
        Assert.True(_shell.CreateProject(new NewProjectViewModel { Name = "Loop", Region = "Ontario", Title = "Trip" }, () => false));
        Assert.True(await _shell.SaveProjectAsync(ProjectPath));
        Assert.False(_shell.CanReplaceRecording);
        await File.WriteAllTextAsync(Input, Gpx(Track));
        Assert.True(await _shell.ImportRecordingAsync(Input), _shell.SaveStatus);
        var project = _shell.Project!;
        if (links)
        {
            var geometry = new RouteGeometry(project);
            var bounds = geometry.GetBounds()!;
            var lookup = RouteOnlyMap.Prepare(geometry, bounds.Projection, project.Theme.Current, project.Layers)
                .LandmarkRoute(project);
            var visit = lookup.Near(bounds.Projection.Project(new(-75, 46)), 1)[0].Occurrence;
            var landmark = project.AddLandmark("Falls", visit, lookup);
            project.EditLandmark(landmark, "Falls", new() { OffsetX = 12, Icon = LandmarkIcon.Diamond });
            project.ApplyMinimap(new(Guid.NewGuid(), "Linked", 960, 720, landmark.Id, null), null, lookup);
            project.ApplyMinimap(new(Guid.NewGuid(), "Independent", 800, 600, null, visit), null, lookup);
        }
        Assert.True(await _shell.SaveProjectAsync(ProjectPath));
        await File.WriteAllTextAsync(Input, Gpx(Track + Track));
        return project;
    }

    [Fact]
    public async Task CancellationUnresolvedAndStaleReviewsNeverCopyOrReplace()
    {
        var project = await OpenAsync();
        var original = project.Recording;
        var landmarks = project.Landmarks;
        var maps = project.Minimaps;
        Assert.False(await _shell.ReplaceRecordingAsync(Input, _ => Task.FromResult(false)));
        Assert.False(await _shell.ReplaceRecordingAsync(Input, review =>
        {
            Assert.False(review.CanConfirm);
            Assert.Contains("Linked", review.Items[0].Description);
            Assert.Equal("Unresolved", review.Items[1].Status);
            review.Remove();
            return Task.FromResult(true);
        }));
        Assert.False(await _shell.ReplaceRecordingAsync(Input, _ => Task.FromResult(true), new CancellationToken(true)));
        Assert.False(_shell.HasUnsavedProject);
        Assert.True(landmarks == project.Landmarks && maps == project.Minimaps);
        Assert.False(await _shell.ReplaceRecordingAsync(Input, review =>
        {
            foreach (var row in review.Items) { review.Selected = row; review.Remove(); }
            project.EditLandmark(landmarks[0], "Changed", landmarks[0].Style);
            return Task.FromResult(true);
        }));
        Assert.Equal("Changed", project.Landmarks[0].Name);
        Assert.Same(original, project.Recording);
        Assert.Single(project.Assets);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder.FullName, "Assets", "Tracks")));
    }

    [Fact]
    public async Task ExplicitReturnVisitAndRemovalSurviveUndoRedoAndReopen()
    {
        var project = await OpenAsync();
        var old = project.Recording;
        var oldId = project.RecordingAssetId;
        var landmarks = project.Landmarks;
        var maps = project.Minimaps;
        Assert.True(await _shell.ReplaceRecordingAsync(Input, async review =>
        {
            await review.FindAsync();
            Assert.Equal(4, review.Visits.Length);
            Assert.Null(review.Choice);
            review.Assign();
            Assert.False(review.CanConfirm);
            review.Choice = review.Visits[^1];
            review.Assign();
            review.Selected = review.Items[1];
            review.Remove();
            review.Reset();
            Assert.False(review.CanConfirm);
            review.Remove();
            return review.CanConfirm;
        }), _shell.SaveStatus);
        var next = Assert.Single(project.Landmarks);
        Assert.Equal(landmarks[0].Id, next.Id);
        Assert.Equal(landmarks[0].Style, next.Style);
        Assert.Equal(1, next.Occurrence.SegmentIndex);
        Assert.Equal(2, next.Occurrence.StartIndex);
        Assert.Equal(project.RecordingAssetId, next.Occurrence.RouteId);
        Assert.NotEqual(oldId, project.RecordingAssetId);
        Assert.Equal(maps[0], Assert.Single(project.Minimaps));
        Assert.Equal(2, _shell.SegmentCount);
        Assert.True(await _shell.SaveProjectAsync(ProjectPath), _shell.SaveStatus);
        _shell.Undo();
        Assert.Same(old, project.Recording);
        Assert.Equal(oldId, project.RecordingAssetId);
        Assert.True(landmarks == project.Landmarks && maps == project.Minimaps);
        Assert.Equal(1, _shell.SegmentCount);
        _shell.Redo();
        Assert.False(_shell.HasUnsavedProject);
        Assert.Same(next, Assert.Single(project.Landmarks));
        Assert.True(await _shell.OpenProjectAsync(ProjectPath, () => false), _shell.OpenError);
        Assert.Equal(next, Assert.Single(_shell.Project!.Landmarks));
        Assert.Equal(maps[0], Assert.Single(_shell.Project.Minimaps));
        Assert.Equal(2, _shell.Project.Assets.Count);
    }

    [Fact]
    public async Task RemovingLandmarkRemovesItsMapsOnlyAndExplicitDistanceReanchorsStandalone()
    {
        var project = await OpenAsync();
        var maps = project.Minimaps;
        Assert.True(await _shell.ReplaceRecordingAsync(Input, async review =>
        {
            review.Remove();
            review.Selected = review.Items[1];
            review.Distance = "10";
            await review.FindAsync();
            review.Choice = Assert.Single(review.Visits);
            review.Assign();
            return true;
        }), _shell.SaveStatus);
        Assert.Empty(project.Landmarks);
        var remaining = Assert.Single(project.Minimaps);
        Assert.Equal(maps[1].Id, remaining.Id);
        Assert.Equal(10, remaining.Visit!.DistanceMetres, 6);
        Assert.Equal(project.RecordingAssetId, remaining.Visit.RouteId);
        _shell.Undo();
        Assert.True(maps == project.Minimaps);
    }

    [Fact]
    public async Task OldCompositionsCannotRenderAgainstTheNewRouteAndHistoryRetainsTheLastReplacement()
    {
        var project = await OpenAsync();
        var oldMap = project.Minimaps[1];
        var history = new AdventureProject.History(project);
        project.RecordingChanged += (_, _) => history.Record();
        Assert.True(await _shell.ReplaceRecordingAsync(Input, review =>
        {
            foreach (var row in review.Items) { review.Selected = row; review.Remove(); }
            return Task.FromResult(true);
        }));
        var geometry = new RouteGeometry(project);
        var bounds = geometry.GetBounds()!;
        var scene = RouteOnlyMap.Prepare(geometry, bounds.Projection, project.Theme.Current, project.Layers);
        Assert.Throws<InvalidDataException>(() => new MinimapSnapshot(project, oldMap, scene, bounds));
        var previous = project.Recording;
        Assert.True(await _shell.ReplaceRecordingAsync(Input, _ => Task.FromResult(true)));
        history.LimitPreviousRecordings(previous!.SampleCount);
        history.Move(false);
        Assert.Same(previous, project.Recording);
        Assert.False(history.CanUndo);
    }

    [Fact]
    public async Task InvalidTrackReadOnlyAndOutOfGridPlaceCannotReplaceTheRecording()
    {
        var project = await OpenAsync();
        using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await reader.OpenProjectAsync(ProjectPath, () => false, confirmReadOnly: () => true));
        Assert.False(reader.CanReplaceRecording);
        await File.WriteAllTextAsync(Input, "invalid");
        Assert.False(await _shell.ReplaceRecordingAsync(Input, _ => throw new Exception("Unexpected prompt")));
        Assert.Contains("VMS-IMPORT-", _shell.SaveStatus);
        Assert.True(_shell.CanReplaceRecording);
        project.SetLabels(project.Labels with { Places = [new("Original", new(-75, 46))] });
        await File.WriteAllTextAsync(Input, Gpx(Track.Replace("-75", "-15").Replace("-74", "-14")));
        Assert.False(await _shell.ReplaceRecordingAsync(Input, _ => throw new Exception("Unexpected prompt")));
        Assert.Single(project.Assets);
    }

    [Fact]
    public void CompiledDialogRequiresAnExplicitChoiceEvenAtCrossings()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await OpenAsync();
                    Assert.False(await _shell.ReplaceRecordingAsync(Input, async review =>
                    {
                        var window = new RecordingReplacementWindow(review);
                        try
                        {
                            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                            var affected = Assert.IsType<ListBox>(window.FindName("Affected"));
                            var visits = Assert.IsType<ListBox>(window.FindName("NewVisits"));
                            var confirm = Assert.IsType<Button>(window.FindName("ConfirmReplacement"));
                            Assert.Equal(2, affected.Items.Count);
                            Assert.False(confirm.IsEnabled);
                            await review.FindAsync();
                            Assert.Equal(4, visits.Items.Count);
                            Assert.Null(visits.SelectedItem);
                            visits.SelectedIndex = 3;
                            review.Assign();
                            affected.SelectedIndex = 1;
                            Assert.Empty(visits.Items);
                            review.Remove();
                            Assert.True(confirm.IsEnabled);
                            review.Reset();
                            Assert.False(confirm.IsEnabled);
                            return false;
                        }
                        finally { window.Close(); }
                    }));
                }
                catch (Exception error) { failure = error; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.Null(failure);
    }

    [Fact]
    public async Task ReplacementWithoutLinksStillRequiresConfirmationAndOneUndo()
    {
        var project = await OpenAsync(false);
        var original = project.Recording;
        Assert.False(await _shell.ReplaceRecordingAsync(Input, _ => Task.FromResult(false)));
        Assert.True(await _shell.ReplaceRecordingAsync(Input, review => Task.FromResult(review.Items.IsEmpty && review.CanConfirm)));
        Assert.NotSame(original, project.Recording);
        _shell.Undo();
        Assert.Same(original, project.Recording);
    }
}
