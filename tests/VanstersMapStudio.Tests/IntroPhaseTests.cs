using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class IntroPhaseTests
{
    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.005, 46), new(-75.001, 46.002), new(-74.995, 46)]]
    };

    [Theory]
    [InlineData(15, 30, 1, 60, 120, 390, 450)]
    [InlineData(10, 30, 1, 40, 80, 260, 300)]
    [InlineData(15, 60000, 1001, 120, 240, 779, 899)]
    [InlineData(10, 30000, 1001, 40, 80, 260, 300)]
    [InlineData(4, 1, 1, 1, 2, 3, 4)]
    public void DirectSeeksMatchSequentialFramesOnBothSidesOfEveryBoundary(int seconds, int numerator,
        int denominator, int approach, int travel, int hold, int count)
    {
        var output = new ProjectOutput(seconds, new ExportPreset(IntroResolution.HD, numerator, denominator,
            960, 720, ExportPreset.Default.Control));
        var schedule = Assert.IsType<IntroSchedule>(output.Schedule);
        Assert.Equal(count, schedule.FrameCount);
        if (seconds == 15) Assert.Equal(new PhaseStarts(2, 4, 13), schedule.Starts);
        if (seconds == 10) Assert.Equal(new PhaseStarts(1.333m, 2.667m, 8.667m), schedule.Starts);
        var bounds = new RouteGeometry(Trip()).GetBounds()!;
        var size = output.Video.Size;
        var fit = bounds.Fit(size);
        var sequential = Enumerable.Range(0, count).Select(i => schedule.CameraAt(i, bounds, size)).ToArray();
        foreach (int i in new[] { hold, approach - 1, count - 1, travel, approach, 0, hold - 1, travel - 1 })
        {
            var position = schedule.AtFrame(i);
            var expected = i < approach ? IntroPhase.Establish : i < travel ? IntroPhase.Approach :
                i < hold ? IntroPhase.Travel : IntroPhase.FinalHold;
            Assert.Equal(expected, position.Phase);
            Assert.Equal(i, position.FrameIndex);
            Assert.InRange(i, position.StartFrame, position.EndExclusive - 1);
            if (i == 0 || i == approach || i == travel || i == hold) Assert.Equal(0, position.Fraction);
            var camera = schedule.CameraAt(i, bounds, size);
            Assert.Equal(sequential[i], camera);
            Assert.Equal(fit.Center, camera.Center);
            if (i <= approach) Assert.Equal(2 * fit.MetresPerPixel, camera.MetresPerPixel);
            if (i >= travel) Assert.Equal(fit, camera);
        }
        for (int i = approach + 1; i <= travel; i++)
            Assert.True(sequential[i].MetresPerPixel < sequential[i - 1].MetresPerPixel);
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.AtFrame(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.AtFrame(count));
    }

    [Fact]
    public void CustomStartsAreFixedInSecondsAndNeverSilentlyReorderedOrClamped()
    {
        var project = Trip();
        var custom = new PhaseStarts(1.05m, 3, 8);
        project.SetOutput(10, ExportPreset.Default, custom);
        Assert.Equal(32, project.Output.Schedule!.ApproachFrame);
        project.SetIntroDuration(15);
        Assert.Equal(240, project.Output.Schedule!.HoldFrame);
        Assert.Equal(450, project.Intro.FrameCount);
        var saved = project.Output;
        Assert.Throws<ArgumentException>(() => project.SetIntroDuration(8));
        foreach (var invalid in new PhaseStarts[] { new(0, 2, 3), new(-1, 2, 3), new(3, 2, 4),
            new(2, 2, 4), new(2, 3, 3), new(2, 4, 15), new(2, 4, 16), new(1.1111m, 2, 3),
            new(0.001m, 1, 3), new(2, 2.001m, 4), new(1, 3, 14.999m) })
        {
            Assert.Throws<ArgumentException>(() => project.SetOutput(15, ExportPreset.Default, invalid));
            Assert.Same(saved, project.Output);
        }
        Assert.Throws<ArgumentException>(() =>
            project.SetOutput(0.1m, ExportPreset.Default, new(0.02m, 0.04m, 0.06m)));
        project.SetOutput(0.1m, ExportPreset.Default, null);
        Assert.Null(project.Output.Schedule);
        project.SetIntroDuration(10);
        Assert.Equal(40, project.Output.Schedule!.ApproachFrame);
    }

    [Fact]
    public async Task LocaleAwareEditsRoundTripAndBadPhaseDataDoesNotReplaceProject()
    {
        var folder = Directory.CreateTempSubdirectory("Phases");
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "North" }, () => false));
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            Assert.True(await shell.SaveProjectAsync(path));
            string automatic = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("CustomPhases", automatic);
            var draft = shell.PhaseEditor!;
            draft.Custom = true;
            draft.Approach = "1,5";
            draft.Travel = "3";
            shell.DurationText = "10";
            shell.PresetEditor!.Rate = "25";
            foreach (var bad in new[] { "bad", "3", "3,001", "10", "4.5", "4,0001" })
            {
                draft.Hold = bad;
                shell.ApplyOutput();
                Assert.NotNull(shell.DurationError);
                Assert.False(shell.HasUnsavedProject);
                Assert.Equal(450, shell.Project!.Intro.FrameCount);
            }
            draft.Hold = "8,5";
            shell.ApplyOutput();
            Assert.Null(shell.DurationError);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(213, shell.Project!.Output.Schedule!.HoldFrame);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            var json = await File.ReadAllTextAsync(path);
            Assert.Contains("8.5", json);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.True(shell.PhaseEditor!.Custom);
            Assert.Equal("1,5", shell.PhaseEditor.Approach);
            var active = shell.Project!;
            Assert.Equal(new PhaseStarts(1.5m, 3m, 8.5m), active.Output.CustomPhases);
            Assert.False(shell.HasUnsavedProject);

            using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            reader.ChooseIntroLength(false);
            reader.PhaseEditor!.Custom = false;
            reader.ApplyOutput();
            Assert.Equal(active.Output.CustomPhases, reader.Project!.Output.CustomPhases);
            Assert.False(reader.HasUnsavedProject);

            var doc = JsonNode.Parse(json)!;
            doc["CustomPhases"]!["TravelSeconds"] = 1;
            string other = Path.Combine(folder.FullName, "Other.vmsproj");
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.False(await shell.OpenProjectAsync(other, () => true));
            Assert.Same(active, shell.Project);
            shell.ChooseIntroLength(true);
            shell.ApplyOutput();
            Assert.Null(shell.Project!.Output.CustomPhases);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(33, shell.Project.Output.Schedule!.ApproachFrame);
            await File.WriteAllTextAsync(other, automatic);
            Assert.True(await shell.OpenProjectAsync(other, () => true));
            Assert.Equal(new PhaseStarts(2, 4, 13), shell.Project!.Output.Schedule!.Starts);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task CameraPreviewRefitsOnResizeAndManualNavigationExitsWithoutEditing()
    {
        var trip = Trip();
        var output = trip.Output;
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        view.ProgressPercent = 42;
        view.ShowIntroCamera = true;
        view.IntroFrame = 90;
        var bounds = new RouteGeometry(trip).GetBounds()!;
        await view.ResizeAsync(new(800, 500));
        var midpoint = view.Camera;
        Assert.Equal(1.5 * bounds.Fit(view.Size).MetresPerPixel, midpoint.MetresPerPixel);
        Assert.Contains("Approach", view.CameraPhase);
        await view.PanAsync(7, 0);
        Assert.False(view.ShowIntroCamera);
        Assert.Equal(midpoint.MetresPerPixel, view.Camera.MetresPerPixel);
        view.ShowIntroCamera = true;
        Assert.Equal(midpoint, view.Camera);
        await view.FitAsync();
        Assert.False(view.ShowIntroCamera);
        Assert.Equal(bounds.Fit(view.Size), view.Camera);
        Assert.Equal(42, view.ProgressPercent);
        Assert.Same(output, trip.Output);
    }
}
