using System;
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

public sealed class TravelEasingTests
{
    private static readonly PhaseStarts Starts = new(1, 2, 8);

    [Theory]
    [InlineData(TravelEasing.Linear, 0.25, 0.75)]
    [InlineData(TravelEasing.EaseIn, 0.0625, 0.5625)]
    [InlineData(TravelEasing.EaseOut, 0.4375, 0.9375)]
    [InlineData(TravelEasing.EaseInOut, 0.15625, 0.84375)]
    public void DistanceIsMonotonicAndIndependentOfSeekOrder(TravelEasing easing, double quarter, double threeQuarters)
    {
        const double total = 12345.67;
        var schedule = new ProjectOutput(10, ExportPreset.Default, Starts, easing).Schedule!;
        Assert.Equal(60, schedule.TravelFrame);
        Assert.Equal(240, schedule.HoldFrame);
        Assert.Equal(total, schedule.DistanceAt(299, total));
        Assert.Equal(quarter, schedule.ProgressAt(105));
        Assert.Equal(threeQuarters, schedule.ProgressAt(195));
        Assert.Equal(0, schedule.DistanceAt(0, total));

        var rational = new ExportPreset(IntroResolution.UHD, 30000, 1001, 960, 720, ExportPreset.Default.Control);
        foreach (var timeline in new[] { schedule, new ProjectOutput(15, rational, easing: easing).Schedule!,
            new ProjectOutput(0.133m, ExportPreset.Default, easing: easing).Schedule! })
        {
            double previous = 0;
            for (int index = 0; index < timeline.FrameCount; index++)
            {
                var distance = timeline.DistanceAt(index, total);
                Assert.InRange(distance, previous, total);
                if (index <= timeline.TravelFrame) Assert.Equal(0, distance);
                else if (index < timeline.HoldFrame) Assert.True(distance > previous && distance < total);
                else Assert.Equal(total, distance);
                previous = distance;
            }
            Assert.Equal(total, previous);
            Assert.Equal(0, timeline.DistanceAt(timeline.HoldFrame, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => timeline.ProgressAt(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => timeline.DistanceAt(timeline.FrameCount, total));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.DistanceAt(90, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.DistanceAt(90, -1));
        Assert.Throws<ArgumentException>(() => new ProjectOutput(10, ExportPreset.Default, Starts, (TravelEasing)99));
    }

    [Fact]
    public void BothGapEndpointsRevealAtTheExactThresholdWithDistinctAnchors()
    {
        const double step = 1d / 1024;
        var trip = new AdventureProject("Gap", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75 - 2 * step, 0), new(-75 - step, 0)],
                [new(-75 + step, 0), new(-75 + 2 * step, 0)]]
        };
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, trip.Theme.Current, trip.Layers);
        var search = map.LandmarkRoute(trip);
        var visits = search.AtDistance(map.TotalMetres / 2);
        trip.AddLandmark("Arrival", visits[0].Occurrence, search);
        trip.AddLandmark("Departure", visits[1].Occurrence, search);
        var output = new ProjectOutput(10, ExportPreset.Default, Starts, TravelEasing.EaseInOut);
        var snapshot = new IntroSnapshot(output, map, bounds, null, trip.Margins, landmarks: trip.Landmarks);
        Assert.Equal(visits[0].Occurrence.DistanceMetres, snapshot.Schedule.DistanceAt(150, map.TotalMetres));
        foreach (int index in new[] { 151, 149, 150, 149 })
        {
            var items = snapshot.Evaluate(index).State.Foreground;
            var symbols = items.OfType<LandmarkSymbol>().Select(symbol => symbol.Position);
            var labels = items.OfType<MapText>().Select(label => label.Text);
            if (index < 150)
            {
                Assert.Empty(symbols);
                Assert.Empty(labels);
                continue;
            }
            Assert.Equal(visits.Select(v => bounds.Projection.Project(v.Occurrence.Location)), symbols);
            Assert.Equal(["Arrival", "Departure"], labels);
        }
    }

    [Fact]
    public void MarkerAndProgressShareTheEasedDistanceAcrossGapsAndRepeatedPositions()
    {
        // Equal travel on each side of a gap, with unequal sample counts.
        const double step = 1d / 1024;
        var trip = new AdventureProject("Gap", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [
                [new(-75 - 2 * step, 0), new(-75 - step, 0)],
                [], [new(-75, 0)],
                [new(-75 + step, 0), new(-75 + step, 0), new(-75 + 2 * step, 0)]]
        };
        var route = new RouteGeometry(trip);
        var bounds = route.GetBounds()!;
        var size = new FrameSize(640, 360);
        var camera = bounds.Fit(size);
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, trip.Theme.Current, trip.Layers);
        var schedule = new ProjectOutput(10, ExportPreset.Default, Starts, TravelEasing.EaseInOut).Schedule!;
        FrameState At(int index) => map.At(index, schedule.DistanceAt(index, map.TotalMetres), camera,
            size, null, trip.Margins, []);

        var start = Assert.IsType<ActivityMarker>(Assert.Single(At(60).Foreground));
        Assert.Equal(bounds.Projection.Project(trip.RouteSegments[0][0]), start.Position);
        var next = At(151).Foreground;
        var tip = Assert.IsType<RouteStroke>(next[1]).Tip!.Value;
        Assert.Equal(1, tip.StartIndex);
        Assert.Equal(tip.Position, Assert.IsType<ActivityMarker>(next[^1]).Position);
        var gap = At(150).Foreground;
        Assert.Equal(2, gap.Length);
        Assert.Null(Assert.IsType<RouteStroke>(gap[0]).Tip);
        Assert.Equal(bounds.Projection.Project(trip.RouteSegments[0][1]), Assert.IsType<ActivityMarker>(gap[^1]).Position);
        var finish = At(240).Foreground;
        Assert.Equal(3, finish.Length);
        Assert.All(finish.OfType<RouteStroke>(), stroke => Assert.Null(stroke.Tip));
        Assert.Equal(bounds.Projection.Project(trip.RouteSegments[3][^1]), Assert.IsType<ActivityMarker>(finish[^1]).Position);
    }

    [Fact]
    public async Task PreviewMatchesTheEasedFrameAndRestoresManualPosition()
    {
        var trip = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.003, 0), new(-74.997, 0)]]
        };
        trip.SetOutput(10, ExportPreset.Default, Starts, TravelEasing.EaseIn);
        var original = trip.Output;
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        view.ProgressPercent = 37;
        view.IntroFrame = 105;
        view.ShowIntroCamera = true;
        var size = new FrameSize(640, 360);
        await view.ResizeAsync(size);
        await view.LoadAsync();
        Assert.Equal(6.25, view.ProgressPercent);
        var automatic = new byte[size.ByteCount];
        view.Image!.CopyPixels(automatic, size.Stride, 0);
        view.ProgressPercent = 80;
        Assert.Equal(6.25, view.ProgressPercent);
        view.IntroFrame = 240;
        Assert.Equal(100, view.ProgressPercent);
        view.IntroFrame = 60;
        Assert.Equal(0, view.ProgressPercent);
        await view.FitAsync();
        Assert.Equal(37, view.ProgressPercent);
        view.ProgressPercent = 6.25;
        await view.FitAsync();
        var manual = new byte[size.ByteCount];
        view.Image!.CopyPixels(manual, size.Stride, 0);
        Assert.Equal(automatic, manual);
        Assert.Same(original, trip.Output);
    }

    [Fact]
    public async Task EasingSurvivesSaveReopenAndDurationChangesAndOlderFilesUseLinear()
    {
        var folder = Directory.CreateTempSubdirectory("Easing");
        try
        {
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "North" }, () => false));
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            Assert.True(await shell.SaveProjectAsync(path));
            var project = shell.Project!;
            var original = project.Output;
            var draft = shell.PhaseEditor!;
            Assert.Equal(TravelEasing.Linear, draft.Easing);
            draft.Easing = (TravelEasing)99;
            shell.ApplyOutput();
            Assert.NotNull(shell.DurationError);
            Assert.Same(original, project.Output);
            Assert.False(shell.HasUnsavedProject);
            draft.Easing = TravelEasing.EaseOut;
            shell.ApplyOutput();
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(TravelEasing.Linear, original.Schedule!.Easing);
            shell.ChooseIntroLength(true);
            shell.ApplyOutput();
            Assert.Equal(TravelEasing.EaseOut, project.Output.Schedule!.Easing);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.Equal(TravelEasing.EaseOut, shell.PhaseEditor!.Easing);
            Assert.Equal(0.75, shell.Project!.Output.Schedule!.ProgressAt(170));
            Assert.False(shell.HasUnsavedProject);
            using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            reader.PhaseEditor!.Easing = TravelEasing.Linear;
            reader.ApplyOutput();
            Assert.Equal(TravelEasing.EaseOut, reader.Project!.Output.Easing);

            var doc = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            var other = Path.Combine(folder.FullName, "Other.vmsproj");
            var active = shell.Project;
            doc["Easing"] = "Unknown";
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.False(await shell.OpenProjectAsync(other, () => true));
            Assert.Same(active, shell.Project);
            doc.Remove("Easing");
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.True(await shell.OpenProjectAsync(other, () => false));
            Assert.Equal(TravelEasing.Linear, shell.Project!.Output.Easing);
        }
        finally { folder.Delete(true); }
    }
}
