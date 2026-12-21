using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class SegmentOrderTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Segment order ");
    private string At(string path) => Path.Combine(_folder.FullName, path);
    public void Dispose() => _folder.Delete(true);

    private const string Fixture = """
        <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
          <trk><trkseg>
            <trkpt lon="-74.9995" lat="0"><time>2026-01-01T00:02:00Z</time></trkpt>
            <trkpt lon="-74.9990" lat="0"><time>2026-01-01T00:03:00Z</time></trkpt>
          </trkseg><trkseg>
            <trkpt lon="-75.0010" lat="0"><ele>10</ele><time>2026-01-01T00:00:00Z</time></trkpt>
            <trkpt lon="-75.0005" lat="0"><time>2026-01-01T00:01:00Z</time></trkpt>
          </trkseg></trk>
        </gpx>
        """;

    [Fact]
    public async Task MoveUndoReopenPreviewExportAndRestoreKeepSourceAndVisits()
    {
        string path = At("Trip.vmsproj");
        await File.WriteAllTextAsync(At("input.gpx"), Fixture);
        using var shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Loop", Region = "North" }, () => false));
        Assert.False(shell.CanOrderSegments);
        Assert.True(await shell.SaveProjectAsync(path));
        Assert.True(await shell.ImportRecordingAsync(At("input.gpx")));
        var trip = shell.Project!;
        var original = trip.Recording!;
        Assert.False(original.Review.Timestamps.CanUseTime);
        var route = new RouteGeometry(trip);
        var projection = route.GetBounds()!.Projection;
        var lookup = RouteOnlyMap.Prepare(route, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
        var visit = lookup.AtDistance(25)[0].Occurrence;
        var mark = trip.AddLandmark("Creek", visit, lookup);
        trip.ApplyMinimap(new Minimap(Guid.NewGuid(), "Panel", 960, 720, null, visit), null, lookup);
        trip.ApplyMinimap(new Minimap(Guid.NewGuid(), "Linked", 960, 720, mark.Id, null), null, lookup);
        Assert.True(await shell.SaveProjectAsync(path));
        Assert.True(shell.CanOrderSegments);
        var draft = shell.CreateSegmentOrder();
        Assert.Contains("-75.001000", draft.Rows[1].ToString());
        Assert.Contains("-75.000500", draft.Rows[1].ToString());
        Assert.Equal(0, draft.Move(0, -1));
        Assert.Equal(0, draft.Move(1, -1));
        Assert.Same(original, trip.Recording);
        await draft.ApplyAsync(default);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(trip.Recording!.Review.Timestamps.CanUseTime);
        Assert.Same(original.Segments[1], trip.Recording.Segments[0]);
        Assert.Same(original.Segments[0], trip.Recording.Segments[1]);
        shell.Undo();
        Assert.Same(original, trip.Recording);
        Assert.False(shell.HasUnsavedProject);
        Assert.Equal(visit, trip.Landmarks.Single().Occurrence);
        shell.Redo();
        Assert.True(await shell.SaveProjectAsync(path));
        var limits = new ResourceLimits(new());
        var opened = await new ProjectStorage().OpenAsync(path, limits);
        Assert.Empty(opened.AssetIssues);
        var saved = opened.Project;
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(Fixture),
            await File.ReadAllBytesAsync(At(saved.Assets[saved.RecordingAssetId!.Value].RelativePath)));
        Assert.Equal(Fixture, await File.ReadAllTextAsync(At("input.gpx")));
        var moved = saved.Landmarks.Single().Occurrence;
        Assert.Equal(1, moved.SegmentIndex);
        Assert.Equal(visit.Location, moved.Location);
        Assert.Equal(visit.Fraction, moved.Fraction);
        Assert.Equal(visit.DistanceMetres + original.Distances.CumulativeMetres[1][^1] -
            original.Distances.CumulativeMetres[1][0], moved.DistanceMetres, 6);
        Assert.Equal(moved, saved.Minimaps[0].Visit);
        Assert.Equal(mark.Id, saved.Minimaps[1].LandmarkId);
        Assert.Equal(new[] { 1, 0 }, saved.Recording!.SourceOrder);
        Assert.Equal(111.319490793, saved.Recording.Distances.TotalMetres, 6);
        Assert.Equal(original.Segments[1].Samples.ToArray(), saved.Recording.Segments[0].Samples.ToArray());

        var geometry = new RouteGeometry(saved);
        var bounds = geometry.GetBounds()!;
        var map = RouteOnlyMap.Prepare(geometry, bounds.Projection, saved.Theme.Current, saved.Layers);
        var preview = new IntroSnapshot(saved.Output, map, bounds, null, saved.Margins, landmarks: saved.Landmarks);
        int reveal = Enumerable.Range(0, preview.Schedule.FrameCount)
            .First(i => preview.Schedule.DistanceAt(i, map.TotalMetres) >= moved.DistanceMetres);
        Assert.True(await ExportSnapshot.RunAsync(saved, _folder.FullName, limits, null,
            _ => throw new InvalidOperationException(), (job, token) =>
            {
                foreach (int index in new[] { reveal - 1, reveal })
                {
                    foreach (var frame in new[] { preview.EvaluatePreview(index, new(640, 360)), job.Evaluate(index) })
                        Assert.Equal(index == reveal, frame.State.Foreground.OfType<LandmarkSymbol>().Any());
                }
                foreach (int index in new[] { 0, preview.Schedule.FrameCount - 1 })
                {
                    var expected = bounds.Projection.Project(index == 0 ? original.Geometry[1][0] : original.Geometry[0][1]);
                    foreach (var frame in new[] { preview.EvaluatePreview(index, new(640, 360)), job.Evaluate(index) })
                    {
                        Assert.Equal(expected, frame.State.Foreground.OfType<ActivityMarker>().Single().Position);
                        var strokes = frame.Scene.Layers.OfType<RouteStroke>().ToArray();
                        Assert.Equal(2, strokes.Length);
                        Assert.Equal(bounds.Projection.Project(original.Geometry[1][1]), strokes[0].Points[^1]);
                        Assert.Equal(bounds.Projection.Project(original.Geometry[0][0]), strokes[1].Points[0]);
                    }
                }
                return Task.CompletedTask;
            }));

        var restore = shell.CreateSegmentOrder();
        Assert.Equal(1, restore.Restore(0));
        await restore.ApplyAsync(default);
        Assert.Empty(trip.Recording!.SourceOrder);
        Assert.Equal(visit, trip.Landmarks.Single().Occurrence);
        Assert.True(await shell.SaveProjectAsync(path));
        Assert.DoesNotContain("SegmentOrder", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task CompiledDialogKeepsSelectionAndHandlesEmptySegmentsAcrossTracks()
    {
        var gpx = Fixture.Replace("</trkseg><trkseg>", "</trkseg><trkseg/></trk><trk><trkseg>");
        await File.WriteAllTextAsync(At("input.gpx"), gpx);
        var recording = (await new RecordingImporter().ImportAsync(At("input.gpx"), _folder.FullName,
            null, new ResourceLimits(new()), default)).Recording;
        var reordered = recording.Reorder([2, 1, 0], default);
        Assert.Equal(new SegmentLocation(1, 2), reordered.Review.FirstEmpty);
        var draft = new ViewModels.SegmentOrderViewModel(reordered, (_, _) => throw new InvalidOperationException());
        Assert.Contains("Empty", draft.Rows[1].ToString());

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dialog = new Views.SegmentOrderWindow(draft);
                try
                {
                    dialog.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    var list = Assert.IsType<ListBox>(dialog.FindName("Segments"));
                    var actions = Assert.IsType<WrapPanel>(dialog.FindName("Actions"));
                    void Invoke(string caption, int index)
                    {
                        var button = actions.Children.OfType<Button>().Single(b => caption.Equals(b.Content));
                        button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal(index, list.SelectedIndex);
                        Assert.Equal(2, draft.Rows[index].Source);
                    }
                    Assert.Equal(0, list.SelectedIndex);
                    Invoke("Move _down", 1);
                    Invoke("Move _up", 0);
                    Invoke("_Restore source order", 2);
                    Assert.Equal(new[] { 0, 1, 2 }, draft.Rows.Select(r => r.Source));
                }
                finally { dialog.Close(); }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }

    [Fact]
    public async Task InvalidAndCancelledOrdersCannotPartiallyChangeRecording()
    {
        var limits = new ResourceLimits(new());
        await File.WriteAllTextAsync(At("input.gpx"), Fixture);
        var trip = new AdventureProject("Trip", AdventureActivity.Hiking, "Loop", "North");
        trip.ImportRecording(await new RecordingImporter().ImportAsync(At("input.gpx"), _folder.FullName, null, limits, default));
        var original = trip.Recording;
        await Assert.ThrowsAsync<InvalidDataException>(() => trip.ReorderSegmentsAsync([0, 0], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => trip.ReorderSegmentsAsync([1, -1], default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => trip.ReorderSegmentsAsync([1, 0], new CancellationToken(true)));
        Assert.Same(original, trip.Recording);

        string path = At("Trip.vmsproj");
        var storage = new ProjectStorage();
        await storage.SaveAsync(trip, path, limits);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        foreach (string bad in new[] { "[0]", "[1,1]", "[0,2]", "[1,0]" })
        {
            json["SegmentOrder"] = JsonNode.Parse(bad);
            await File.WriteAllTextAsync(path, json.ToJsonString());
            await Assert.ThrowsAsync<InvalidDataException>(() => storage.OpenAsync(path, limits));
        }
    }
}
