using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MarkerSpeedTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Marker timing ");
    private readonly AdventureProject _trip = new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.002, 46), new(-75, 46.001), new(-74.998, 46)]]
    };
    private string PathTo(string name) => Path.Combine(_folder.FullName, name);
    public void Dispose() => _folder.Delete(true);

    private sealed class Capture : IFrameRenderer
    {
        private readonly Direct2DFrameRenderer _renderer = new();
        public ActivityMarker? Marker { get; private set; }
        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            _renderer.Measure(text, font, token);

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default)
        {
            Marker = state.Foreground.OfType<ActivityMarker>().SingleOrDefault();
            return _renderer.Render(scene, camera, size, state, destination, cancellationToken);
        }
    }

    [Theory]
    [InlineData("18", 24, 25)]
    [InlineData("6", 12, 75)]
    public async Task PlaybackSeekAndReopenedExportAgreeAfterFourAndAHalfSecondsOfTravel(
        string travel, int intro, int percent)
    {
        var clock = new PlaybackTests.PreviewClock();
        var renderer = new Capture();
        using var view = new MapViewportViewModel(_trip, renderer, clock: clock);
        await view.ResizeAsync(new(320, 180));
        await view.LoadAsync();
        view.TravelSecondsText = travel;
        await view.ApplySpeedAsync();
        Assert.Null(view.SpeedError);
        Assert.True(view.ShowIntroCamera);
        Assert.Equal(120, view.IntroFrame);
        Assert.Equal(intro * 30 - 1, view.LastIntroFrame);
        view.Play();
        clock.Advance(TimeSpan.FromSeconds(4.5));
        await view.AdvancePlaybackAsync();
        Assert.Equal(255, view.IntroFrame);
        Assert.Equal(percent, view.ProgressPercent);
        var marker = Assert.IsType<ActivityMarker>(renderer.Marker);
        view.Stop();
        view.SeekText = "255";
        await view.SeekAsync();
        Assert.Equal(marker.Position, renderer.Marker!.Position);

        var limits = new ResourceLimits(new());
        var storage = new ProjectStorage();
        string path = PathTo("Trip.vmsproj");
        await storage.SaveAsync(_trip, path, limits);
        var saved = (await storage.OpenAsync(path, limits)).Project;
        using var reopened = new MapViewportViewModel(saved, renderer);
        Assert.Equal(travel, reopened.TravelSecondsText);
        Assert.True(await ExportSnapshot.RunAsync(saved, _folder.FullName, limits, null,
            _ => throw new InvalidOperationException(), (job, token) =>
            {
                Assert.Equal(intro * 30, job.Output.Timing.FrameCount);
                Assert.Equal(marker.Position, job.Evaluate(255).State.Foreground.OfType<ActivityMarker>().Single().Position);
                return Task.CompletedTask;
            }));
    }

    [Fact]
    public async Task InvalidAndReadOnlyEditsKeepTimingAndCustomEditsRetainRateEasingAndHold()
    {
        var preset = new ExportPreset(IntroResolution.HD, 30000, 1001, 960, 720, ExportPreset.Default.Control);
        _trip.SetOutput(12, preset, new(1, 3, 10), TravelEasing.EaseIn);
        var original = _trip.Output;
        using var locked = new MapViewportViewModel(_trip, new Direct2DFrameRenderer(), true);
        await locked.ResizeAsync(new(320, 180));
        await locked.LoadAsync();
        locked.TravelSecondsText = "12";
        await locked.ApplySpeedAsync();
        Assert.Same(original, _trip.Output);
        using var map = new MapViewportViewModel(_trip, new Direct2DFrameRenderer());
        await map.ResizeAsync(new(320, 180));
        await map.LoadAsync();
        Assert.Equal("7", map.TravelSecondsText);
        foreach (var input in new[] { "", "-1", "0", "0.001", "9999999999999999999999999999" })
        {
            map.TravelSecondsText = input;
            await map.ApplySpeedAsync();
            Assert.NotNull(map.SpeedError);
            Assert.Same(original, _trip.Output);
        }
        map.ShowIntroCamera = true;
        map.IntroFrame = map.LastIntroFrame;
        map.Play();
        map.TravelSecondsText = "4";
        await map.ApplySpeedAsync();
        Assert.False(map.IsPlaying);
        Assert.Null(map.SpeedError);
        Assert.Same(preset, _trip.Output.Preset);
        Assert.Equal(TravelEasing.EaseIn, _trip.Output.Easing);
        Assert.Equal(new PhaseStarts(1, 3, 7), _trip.Output.CustomPhases);
        Assert.Equal(9m, _trip.Intro.Seconds);
        Assert.Equal(_trip.Output.Schedule!.TravelFrame, map.IntroFrame);
    }

    [Fact]
    public async Task PendingDraftIsProtectedAndSpeedIsOneUndoableEdit()
    {
        var path = PathTo("Trip.vmsproj");
        await new ProjectStorage().SaveAsync(_trip, path, new ResourceLimits(new()));
        using var shell = CompositionRoot.CreateLocal(PathTo("App")).CreateMainWindowViewModel();
        Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
        shell.SuspendWorkspace();
        using var map = shell.CreateViewport();
        await map.ResizeAsync(new(320, 180));
        await map.LoadAsync();
        shell.DurationText = "17";
        map.TravelSecondsText = "18";
        await map.ApplySpeedAsync();
        Assert.NotNull(map.SpeedError);
        Assert.Equal("17", shell.DurationText);
        Assert.False(shell.HasUnsavedProject);
        shell.DurationText = "15";
        await map.ApplySpeedAsync();
        Assert.Null(map.SpeedError);
        Assert.Null(shell.WorkspacePreview);
        Assert.Equal("24", shell.DurationText);
        Assert.True(shell.HasUnsavedProject);
        shell.Undo();
        Assert.Null(shell.Project!.Output.CustomPhases);
        Assert.False(shell.HasUnsavedProject);
        shell.Redo();
        Assert.Equal(24m, shell.Project.Intro.Seconds);
    }
}
