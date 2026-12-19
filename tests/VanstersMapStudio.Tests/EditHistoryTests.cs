using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class EditHistoryTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Edit history ");
    private string PathToTrip => Path.Combine(_folder.FullName, "Trip.vmsproj");
    private readonly MainWindowViewModel _shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(true);
    }

    private async Task<AdventureProject> OpenAsync()
    {
        var trip = new AdventureProject("Loop", AdventureActivity.Hiking, "Trail", "North")
        {
            RouteSegments = [[new(-75.003, 46), new(-75, 46), new(-74.997, 46), new(-75, 46)]]
        };
        await new ProjectStorage().SaveAsync(trip, PathToTrip, new ResourceLimits(new()));
        Assert.True(await _shell.OpenProjectAsync(PathToTrip, () => false));
        Assert.False(_shell.CanUndo);
        return _shell.Project!;
    }

    [Fact]
    public async Task ConfirmedLandmarkDeletionAndLinkedMinimapsShareOneUndoAndSaveCheckpoint()
    {
        var trip = await OpenAsync();
        var route = new RouteGeometry(trip);
        var projection = route.GetBounds()!.Projection;
        var lookup = RouteOnlyMap.Prepare(route, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
        var visits = lookup.Near(projection.Project(new(-75, 46)), 1);
        var first = trip.AddLandmark("Falls", visits[0].Occurrence, lookup);
        var second = trip.AddLandmark("Falls", visits[1].Occurrence, lookup);
        second = trip.EditLandmark(second, "Falls", new() { Icon = LandmarkIcon.Diamond, FadeMilliseconds = 250 });
        var linked = new Minimap(Guid.NewGuid(), "Return", 960, 720, second.Id, null);
        var other = linked with { Id = Guid.NewGuid(), LandmarkId = first.Id };
        var wide = linked with { Id = Guid.NewGuid(), Width = 1280 };
        var standalone = linked with { Id = Guid.NewGuid(), LandmarkId = null, Visit = second.Occurrence };
        foreach (var map in new[] { linked, other, wide, standalone }) trip.ApplyMinimap(map, null, lookup);
        var landmarks = trip.Landmarks;
        var maps = trip.Minimaps;
        Assert.True(await _shell.SaveProjectAsync(PathToTrip));
        using (var view = new MapViewportViewModel(trip, new Rendering.Direct2DFrameRenderer()))
        {
            await view.LoadAsync();
            Assert.Same(second, view.SelectedLandmark);
            Assert.False(view.DeleteLandmark(review =>
            {
                Assert.Same(second, review.Landmark);
                Assert.Equal([linked, wide], review.Linked.ToArray());
                return false;
            }));
            Assert.True(landmarks == trip.Landmarks && maps == trip.Minimaps);
            Assert.False(_shell.HasUnsavedProject);
            Assert.Same(second, view.SelectedLandmark);
            Assert.True(view.DeleteLandmark(_ => true));
            Assert.Null(view.SelectedLandmark);
            Assert.Same(standalone, view.SelectedMinimap);
            Assert.Equal([other, standalone], view.SavedMinimaps.ToArray());
            Assert.Same(first, Assert.Single(view.SavedLandmarks));
        }
        Assert.True(_shell.HasUnsavedProject);
        _shell.Undo();
        Assert.False(_shell.HasUnsavedProject);
        Assert.True(landmarks == trip.Landmarks && maps == trip.Minimaps);
        _shell.Redo();
        Assert.True(_shell.HasUnsavedProject);
        Assert.Same(first, Assert.Single(trip.Landmarks));
        Assert.Equal([other, standalone], trip.Minimaps.ToArray());
        Assert.True(await _shell.SaveProjectAsync(PathToTrip));
        Assert.True(await _shell.OpenProjectAsync(PathToTrip, () => false));
        Assert.Equal(first, Assert.Single(_shell.Project!.Landmarks));
        Assert.Equal([other, standalone], _shell.Project.Minimaps.ToArray());
    }

    [Fact]
    public async Task MinimapCreationAndEditsRestoreIndependentSettingsAndSaveCheckpoint()
    {
        var trip = await OpenAsync();
        var route = new RouteGeometry(trip);
        var lookup = RouteOnlyMap.Prepare(route, route.GetBounds()!.Projection, trip.Theme.Current, trip.Layers)
            .LandmarkRoute(trip);
        var map = new Minimap(Guid.NewGuid(), "Lake", 960, 720, null, lookup.AtDistance(12)[0].Occurrence);
        trip.ApplyMinimap(map, null, lookup);
        Assert.True(_shell.HasUnsavedProject);
        Assert.True(await _shell.SaveProjectAsync(PathToTrip));
        var edited = map with
        {
            Name = "Wide", Width = 1280, Camera = new() { Local = true, Zoom = 8, XPercent = 25 },
            Layout = MinimapLayout.Default with { OpacityPercent = 60, Labels = MinimapLabels.None }
        };
        trip.ApplyMinimap(edited, map, lookup);
        Assert.True(_shell.HasUnsavedProject);
        _shell.Undo();
        Assert.False(_shell.HasUnsavedProject);
        Assert.Same(map, Assert.Single(trip.Minimaps));
        _shell.Undo();
        Assert.Empty(trip.Minimaps);
        _shell.Redo();
        _shell.Redo();
        Assert.Same(edited, Assert.Single(trip.Minimaps));
    }

    [Fact]
    public async Task LandmarkAndStyleReplayPreservesOccurrenceAndSavedCheckpoint()
    {
        var trip = await OpenAsync();
        var route = new RouteGeometry(trip);
        var projection = route.GetBounds()!.Projection;
        var lookup = RouteOnlyMap.Prepare(route, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
        var second = lookup.Near(projection.Project(new(-75, 46)), 1)[1];
        var added = trip.AddLandmark("River", second.Occurrence, lookup);
        Assert.True(await _shell.SaveProjectAsync(PathToTrip));
        var edited = trip.EditLandmark(added, "Return", new() { Icon = LandmarkIcon.Diamond, OffsetY = 20,
            FadeMilliseconds = 250, ScaleMilliseconds = 400, HoldMilliseconds = 1000 });
        var style = trip.Theme.Overrides with { RouteWidthPixels = 15 };
        trip.Theme.SetOverrides(style);
        _shell.Undo();
        Assert.Same(edited, Assert.Single(trip.Landmarks));
        Assert.Equal(8, trip.Theme.Current.RouteWidthPixels);
        _shell.Undo();
        Assert.Same(added, Assert.Single(trip.Landmarks));
        Assert.False(_shell.HasUnsavedProject);
        _shell.Undo();
        Assert.Empty(trip.Landmarks);
        Assert.True(_shell.HasUnsavedProject);
        _shell.Redo();
        Assert.False(_shell.HasUnsavedProject);
        _shell.Redo();
        _shell.Redo();
        Assert.Same(edited, Assert.Single(trip.Landmarks));
        Assert.Same(second.Occurrence, trip.Landmarks[0].Occurrence);
        Assert.Same(style, trip.Theme.Overrides);
        Assert.False(_shell.CanRedo);
        Assert.True(await _shell.SaveProjectAsync(PathToTrip));
        Assert.True(await _shell.OpenProjectAsync(PathToTrip, () => false));
        Assert.False(_shell.CanUndo);
        Assert.False(_shell.CanRedo);
        Assert.Equal(edited, Assert.Single(_shell.Project!.Landmarks));
    }

    [Fact]
    public async Task LabelsFontsAndMarginsAreOneEditAndInvalidInputKeepsRedo()
    {
        var trip = await OpenAsync();
        var original = trip.Labels;
        var theme = trip.Theme.Overrides;
        using var view = _shell.CreateViewport();
        await view.ResizeAsync(new(640, 480));
        await view.LoadAsync();
        var draft = view.CreateLabelEditor();
        draft.Title = "New title";
        draft.TitleSize = "36";
        draft.TitleMargin = "12";
        Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
        _shell.Undo();
        Assert.False(_shell.CanUndo);
        Assert.Same(original, trip.Labels);
        Assert.Same(theme, trip.Theme.Overrides);
        Assert.Equal(SafeMargins.Default, trip.Margins);
        _shell.DurationText = "invalid";
        _shell.ApplyOutput();
        Assert.True(_shell.CanRedo);
        _shell.Redo();
        Assert.Equal("New title", trip.Labels.Title);
        Assert.Equal(36, trip.Theme.Current.TitleFont.SizePixels);
        Assert.Equal(12, trip.Margins.TitlePercent);
        _shell.Undo();
        trip.SetLayers(trip.Layers with { Markers = new(false, 55) });
        Assert.False(_shell.CanRedo);
        _shell.Undo();
        Assert.Equal(LayerSettings.Default, trip.Layers);
        _shell.Redo();
        Assert.Equal(new LayerDisplay(false, 55), trip.Layers.Markers);
    }

    [Fact]
    public async Task TimelineReplaysCameraPhasesRateAndEasingWithoutChangingAssets()
    {
        var trip = await OpenAsync();
        var original = trip.Output;
        var preset = new ExportPreset(IntroResolution.UHD, 24, 1, 720, 540, ExportPreset.Default.Control);
        trip.SetOutput(10, preset, new(1, 3, 9), TravelEasing.EaseInOut);
        var changed = trip.Output;
        var bounds = new RouteGeometry(trip).GetBounds()!;
        var camera = changed.Schedule!.CameraAt(42, bounds, preset.IntroSize);
        _shell.Undo();
        Assert.Same(original, trip.Output);
        Assert.Equal("15", _shell.DurationText);
        Assert.Equal(449, _shell.WorkspacePreview!.LastIntroFrame);
        _shell.Redo();
        Assert.Same(changed, trip.Output);
        Assert.Equal(camera, trip.Output.Schedule!.CameraAt(42, bounds, preset.IntroSize));
        Assert.Equal(239, _shell.WorkspacePreview!.LastIntroFrame);
        _shell.Undo();
        trip.Sources.Register(CommercialUseTests.Sample());
        Assert.False(_shell.CanRedo);
        trip.SetIntroDuration(11);
        _shell.Undo();
        Assert.True(_shell.HasUnsavedProject);
        Assert.Single(trip.Sources.Records);
    }

    [Fact]
    public async Task OneOpacityDragIsOneStepAndTheNextDragIsSeparate()
    {
        var trip = await OpenAsync();
        using var view = _shell.CreateViewport();
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        var row = view.LayerRows[0];
        view.SetLayerDrag(true);
        row.Opacity = 80;
        row.Opacity = 65;
        view.SetLayerDrag(false);
        view.SetLayerDrag(true);
        row.Opacity = 42;
        row.Opacity = 25;
        view.SetLayerDrag(false);
        await view.PanAsync(0, 0);
        _shell.Undo();
        Assert.Equal(65, trip.Layers.Labels.OpacityPercent);
        _shell.Undo();
        Assert.Equal(100, trip.Layers.Labels.OpacityPercent);
        Assert.False(_shell.CanUndo);
        Assert.False(_shell.HasUnsavedProject);
        _shell.Redo();
        _shell.Redo();
        Assert.Equal(25, trip.Layers.Labels.OpacityPercent);
    }

    [Fact]
    public async Task CameraHistoryGroupsDragRefitsAndDoesNotDirtyProject()
    {
        await OpenAsync();
        using var view = _shell.CreateViewport();
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        var fit = view.Camera;
        await view.PanAsync(12, -4);
        await view.PanAsync(10, 7, true);
        var pan = view.Camera;
        await view.ZoomAsync(new(80, 200), 2);
        var zoom = view.Camera;
        await view.FitAsync();
        Assert.Equal(fit, view.Camera);
        await view.NavigateViewAsync(false);
        Assert.Equal(zoom, view.Camera);
        await view.NavigateViewAsync(false);
        Assert.Equal(pan, view.Camera);
        await view.NavigateViewAsync(false);
        Assert.Equal(fit, view.Camera);
        Assert.False(view.CanGoBack);
        await view.ResizeAsync(new(900, 720));
        Assert.True(view.CanGoForward);
        await view.NavigateViewAsync(true);
        Assert.Equal(pan, view.Camera);
        await view.PanAsync(-10, 0);
        Assert.False(view.CanGoForward);
        Assert.False(_shell.HasUnsavedProject);
        Assert.False(_shell.CanUndo);
    }

    [Fact]
    public async Task BoundedHistoryAndReadOnlyIsolation()
    {
        var trip = await OpenAsync();
        using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(await reader.OpenProjectAsync(PathToTrip, () => false, confirmReadOnly: () => true));
        Assert.True(reader.IsReadOnly);
        for (int i = 0; i < EditHistory<int>.Capacity + 5; i++)
            trip.Theme.SetOverrides(new() { RouteWidthPixels = 10 + i });
        int count = 0;
        while (_shell.CanUndo) { _shell.Undo(); count++; }
        Assert.Equal(EditHistory<int>.Capacity, count);
        Assert.True(_shell.HasUnsavedProject);
        Assert.False(reader.CanUndo);
        Assert.False(reader.CanRedo);
        Assert.False(reader.HasUnsavedProject);
    }
}
