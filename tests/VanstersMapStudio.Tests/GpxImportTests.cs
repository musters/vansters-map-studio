using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class GpxImportTests : IDisposable, IPreviewService, IExportService
{
    [Fact]
    public void SampleAndSegmentLimitsAreIndependentAndSpanTracks()
    {
        const string pair = "<trkpt lat='0' lon='-75'/><trkpt lat='0' lon='-74.999'/>";
        const string first = "<trk><trkseg>" + pair + "</trkseg></trk>";
        const string second = "<trk><trkseg/><trkseg/><trkseg>" + pair + "</trkseg></trk>";
        var limits = new AppSettings(SampleCount: 4);
        var parsed = Parse(Tracks(first + second), limits);
        Assert.Equal(4, parsed.SampleCount);
        Assert.Equal(4, parsed.Segments.Length);
        Assert.Throws<InvalidDataException>(() => Parse(Tracks(first + second.Replace(
            "</trkseg>", "<trkpt lat='0' lon='-74.998'/></trkseg>")), limits));
        Assert.Throws<InvalidDataException>(() => Parse(Tracks(first + second + "<trk><trkseg/></trk>"), limits));
    }

    public bool CanRenderPreview => false;
    public bool CanExport => false;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Recorded GPX ");
    public void Dispose() => _folder.Delete(true);

    private const string Fixture = """
        <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1" creator="StravaGPX">
          <trk><trkseg>
            <trkpt lat="47.2" lon="-79.5"><ele>302.75</ele><time>2026-01-02T01:30:05.125-05:00</time>
              <extensions><time>ignore</time></extensions>
            </trkpt><trkpt lat="47.3" lon="-79.4"/>
          </trkseg><trkseg><trkpt lat="47" lon="-79"><time>2026-01-02T07:00:00Z</time></trkpt></trkseg></trk>
          <trk><trkseg><trkpt lat="48" lon="-80"/></trkseg></trk>
        </gpx>
        """;

    private static RecordedGpx Parse(string xml, AppSettings? settings = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return GpxReader.Read(stream, new ResourceLimits(settings ?? new()), CancellationToken.None);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.1")]
    public void ReadsTracksSegmentsAndOptionalSampleData(string version)
    {
        var recording = Parse(Fixture.Replace("1.1", version).Replace("1/1", version.Replace('.', '/')));
        Assert.Equal(version, recording.Version);
        Assert.Equal(2, recording.TrackCount);
        Assert.Equal(4, recording.SampleCount);
        Assert.Equal(new[] { 0, 0, 1 }, recording.Segments.Select(s => s.TrackIndex));
        var samples = recording.Segments[0].Samples;
        Assert.Equal(-79.5, samples[0].Position.Longitude);
        Assert.Equal(47.2, samples[0].Position.Latitude);
        Assert.Equal(302.75, samples[0].ElevationMetres);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 6, 30, 5, 125, TimeSpan.Zero), samples[0].TimeUtc);
        Assert.Equal(TimeSpan.Zero, samples[0].TimeUtc!.Value.Offset);
        Assert.Null(samples[1].TimeUtc);
        Assert.Null(samples[1].ElevationMetres);
    }

    [Fact]
    public void TimestampOrderUsesUtcAcrossTracksAndIncludesStationarySamples()
    {
        var recording = Parse(Tracks("""
            <trk><trkseg>
              <trkpt lat='0' lon='0'><time>2026-01-02T01:00:00+02:00</time></trkpt>
              <trkpt lat='0' lon='0'><time>2026-01-01T23:00:00.125</time></trkpt>
            </trkseg><trkseg/></trk>
            <trk><trkseg><trkpt lat='0' lon='1'><time>2026-01-01T18:00:01-05:00</time></trkpt></trkseg></trk>
            """));
        Assert.True(recording.Review.Timestamps.CanUseTime);
        Assert.Equal(3, recording.Review.Timestamps.SampleCount);
        Assert.Equal(1, recording.Review.RepeatedPositions);
        var start = new DateTimeOffset(2026, 1, 1, 23, 0, 0, TimeSpan.Zero);
        var times = recording.Segments.SelectMany(s => s.Samples).Select(p => p.TimeUtc!.Value).ToArray();
        Assert.All(times, time => Assert.Equal(TimeSpan.Zero, time.Offset));
        Assert.Equal(new[] { start, start.AddMilliseconds(125), start.AddSeconds(1) }, times);
    }

    [Fact]
    public void ReviewReportsEachTimingProblemInOriginalSampleOrder()
    {
        var recording = Parse(Tracks("""
            <trk><trkseg>
              <trkpt lat='0' lon='0'><time>2026-01-01T12:00:00Z</time></trkpt>
              <trkpt lat='0' lon='0'/>
            </trkseg><trkseg><trkpt lat='0' lon='1'><time>2026-01-01T07:00:00-05:00</time></trkpt></trkseg></trk>
            <trk><trkseg/><trkseg><trkpt lat='0' lon='1'><time>2026-01-01T11:59:59Z</time></trkpt></trkseg></trk>
            """));
        var review = recording.Review.Timestamps;
        Assert.False(review.CanUseTime);
        Assert.Equal(1, review.MissingCount);
        Assert.Equal(new SampleLocation(1, 1, 2), review.FirstMissing);
        Assert.Equal(new SampleLocation(1, 2, 1), review.FirstEqual);
        Assert.Equal(new SampleLocation(2, 2, 1), review.FirstBackward);
    }

    [Theory]
    [InlineData("", "", "no timestamps", false)]
    [InlineData("12:00:00Z", "", "Missing timestamps (1)", false)]
    [InlineData("12:00:00Z", "14:00:00+02:00", "Repeated timestamp", false)]
    [InlineData("12:00:00Z", "11:59:59Z", "Time goes backward", false)]
    [InlineData("12:00:00Z", "12:00:01Z", "increase in UTC", true)]
    public async Task TimeEligibilitySurvivesReopeningWithoutAffectingDistance(
        string first, string second, string explanation, bool eligible)
    {
        static string Time(string clock) => clock.Length == 0 ? "" : $"<time>2026-01-01T{clock}</time>";
        string input = Path.Combine(_folder.FullName, "time.gpx");
        string destination = Path.Combine(_folder.FullName, "time.vmsproj");
        await File.WriteAllTextAsync(input, Tracks($"""
            <trk><trkseg>
              <trkpt lat='0' lon='0'>{Time(first)}</trkpt>
              <trkpt lat='0' lon='0.001'>{Time(second)}</trkpt>
            </trkseg></trk>
            """));
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Trip", Region = "North" }, () => false));
        Assert.True(await shell.SaveProjectAsync(destination));
        Assert.True(await shell.ImportRecordingAsync(input), shell.SaveStatus);
        Assert.Contains(explanation, shell.ProcessingSummary);
        Assert.True(await shell.SaveProjectAsync(destination));
        Assert.True(await shell.OpenProjectAsync(destination, () => false), shell.OpenError);
        Assert.Contains(explanation, shell.ProcessingSummary);
        var recording = shell.Project!.Recording!;
        Assert.Equal(eligible, recording.Review.Timestamps.CanUseTime);
        Assert.Equal(111.319491, recording.Distances.TotalMetres, 6);
        Assert.Equal(0.5, recording.Distances.PositionAt(recording.Distances.TotalMetres / 2)!.Value.Fraction);
        Assert.False(shell.HasUnsavedProject);
    }

    [Fact]
    public void RejectsDoctypesInvalidFieldsTrailingXmlAndLimits()
    {
        string[] invalid =
        [
            "<!DOCTYPE gpx SYSTEM 'file:///missing.dtd'>" + Fixture,
            "<!DOCTYPE gpx [<!ENTITY x SYSTEM 'file:///secret'>]>" + Fixture.Replace("302.75", "&x;"),
            Fixture + "<extra/>", Fixture[..^6], Fixture.Replace("1/1", "1/0"),
            Fixture.Replace("trkpt", "rtept"), Fixture.Replace("47.2", "NaN"), Fixture.Replace("47.2", "91"),
            Fixture.Replace("302.75", "broken"), Fixture.Replace("302.75", new string('3', 4096)), Fixture.Replace("07:00:00", "42:00:00")
        ];
        foreach (string xml in invalid)
            Assert.Throws<InvalidDataException>(() => Parse(xml));
        Assert.Throws<InvalidDataException>(() => Parse(Fixture, new AppSettings(SampleCount: 3)));
        Assert.Throws<InvalidDataException>(() => Parse(Fixture + new string(' ', 1024 * 1024), new AppSettings(GpxMiB: 1)));
    }

    private static string Tracks(string content) =>
        $"<gpx xmlns=\"http://www.topografix.com/GPX/1/1\" version=\"1.1\">{content}</gpx>";

    [Theory]
    [InlineData("lat='NaN' lon='0'", "latitude")]
    [InlineData("lat='0' lon='INF'", "longitude")]
    [InlineData("lat='0' lon='-180.01'", "longitude")]
    [InlineData("lat='-90.1' lon='0'", "latitude")]
    [InlineData("lat='0'", "longitude")]
    [InlineData("lat='oops' lon='0'", "latitude")]
    public void InvalidCoordinatesIdentifyTrackSegmentPointAndAxis(string attributes, string axis)
    {
        string xml = Tracks($"<trk/><trk><trkseg/><trkseg><trkpt lat='90' lon='180'/><trkpt {attributes}/></trkseg></trk>");
        var error = Assert.Throws<InvalidDataException>(() => Parse(xml));
        Assert.Contains("Track 2, segment 2, point 2", error.Message);
        Assert.Contains(axis, error.Message);
    }

    [Fact]
    public void EmptySegmentsStayIntactAndJumpsNeverSpanGaps()
    {
        var recording = Parse(Tracks("""
            <trk><trkseg><trkpt lat='-90' lon='-180'/></trkseg></trk>
            <trk><trkseg/><trkseg>
              <trkpt lat='0' lon='179.999'/><trkpt lat='0' lon='-179.999'/>
              <trkpt lat='0' lon='-179.999'/><trkpt lat='0' lon='0'/><trkpt lat='0' lon='1'/>
            </trkseg><trkseg/></trk>
            """));
        Assert.Equal(2, recording.Review.EmptySegments);
        Assert.Equal(new SegmentLocation(2, 1), recording.Review.FirstEmpty);
        Assert.Equal(2, recording.Review.SuspiciousJumps);
        Assert.Equal(new JumpLocation(new SegmentLocation(2, 2), 4), recording.Review.FirstJump);
        Assert.Empty(recording.Geometry[1]);
        Assert.Equal(6, recording.SampleCount);
        var error = Assert.Throws<InvalidDataException>(() => Parse(Tracks("<trk><trkseg/></trk>")));
        Assert.Contains("empty", error.Message);
    }

    [Theory]
    [InlineData("0.002", "02", 1)]
    [InlineData("0.002", "10", 0)]
    [InlineData("0.0008", "01", 0)]
    [InlineData("0.002", "00", 0)]
    public void TimedJumpRequiresMeaningfulSeparationAndPositiveElapsedTime(string longitude, string seconds, int expected)
    {
        var recording = Parse(Tracks($"""
            <trk><trkseg>
              <trkpt lat='0' lon='0'><time>2026-01-01T00:00:00Z</time></trkpt>
              <trkpt lat='0' lon='{longitude}'><time>2026-01-01T00:00:{seconds}Z</time></trkpt>
            </trkseg></trk>
            """));
        Assert.Equal(expected, recording.Review.SuspiciousJumps);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedImportPreservesTheSessionAndReportsAPrivateDiagnostic(bool invalidPoint)
    {
        string path = Path.Combine(_folder.FullName, "private-route.gpx");
        string destination = Path.Combine(_folder.FullName, "trip.vmsproj");
        using var shell = new MainWindowViewModel(new ProjectStorage(), this, this,
            new LocalSettingsStore(_folder.FullName), new VanstersMapStudio.Export.VideoToolProbe(),
            new RecordingImporter(), new LocalDiagnosticLog(_folder.FullName));
        Assert.True(shell.CreateProject(new() { Name = "Trip", Region = "Ontario", Title = "Lake" }, () => false));
        Assert.True(await shell.SaveProjectAsync(destination));
        var before = await File.ReadAllBytesAsync(destination);
        var project = shell.Project!;
        project.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        string source = invalidPoint ? Fixture.Replace("47.3", "91") : Fixture + "<unexpected/>";
        await File.WriteAllTextAsync(path, source);
        Assert.False(await shell.ImportRecordingAsync(path));
        Assert.Same(project, shell.Project);
        Assert.True(shell.HasUnsavedProject);
        Assert.True(shell.CanImport);
        Assert.Empty(project.Assets);
        Assert.Empty(project.Sources.Records);
        Assert.Empty(project.RouteSegments);
        Assert.False(Directory.Exists(Path.Combine(_folder.FullName, "Assets")));
        Assert.Equal(before, await File.ReadAllBytesAsync(destination));
        Assert.Equal(source, await File.ReadAllTextAsync(path));
        if (invalidPoint) Assert.Contains("Track 1, segment 1, point 2", shell.SaveStatus);
        string log = await File.ReadAllTextAsync(Path.Combine(_folder.FullName, "studio.jsonl"));
        Assert.Contains("VMS-IMPORT-", shell.SaveStatus);
        Assert.Contains(shell.SaveStatus.Split('(')[^1].TrimEnd(')'), log);
        Assert.DoesNotContain("private-route", log);
        Assert.DoesNotContain("lat=", log);
    }

    [Fact]
    public async Task ProcessingCommandsFollowTheActiveRecording()
    {
        string input = Path.Combine(_folder.FullName, "repeat.gpx");
        await File.WriteAllTextAsync(input, Tracks("<trk><trkseg><trkpt lat='0' lon='1'/><trkpt lat='0' lon='1'/></trkseg></trk>"));
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Trip", Region = "North" }, () => false));
        Assert.True(await shell.SaveProjectAsync(Path.Combine(_folder.FullName, "repeat.vmsproj")));
        Assert.True(await shell.ImportRecordingAsync(input));
        Assert.True(await shell.SaveProjectAsync(shell.ProjectPath!));

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var window = new MainWindow(shell);
                try
                {
                    Assert.Contains("No travel distance", shell.ProcessingSummary);
                    Assert.False(shell.CanOpenMap);
                    Assert.True(MainWindow.CollapsePositions.CanExecute(null, window));
                    Assert.False(MainWindow.ResetProcessing.CanExecute(null, window));
                    MainWindow.CollapsePositions.Execute(null, window);
                    Assert.True(shell.HasUnsavedProject);
                    Assert.Single(shell.Project!.DisplaySegment(0));
                    Assert.False(MainWindow.CollapsePositions.CanExecute(null, window));
                    Assert.True(MainWindow.ResetProcessing.CanExecute(null, window));
                    MainWindow.ResetProcessing.Execute(null, window);
                    Assert.Equal(2, shell.Project.DisplaySegment(0).Count());
                    Assert.False(MainWindow.ResetProcessing.CanExecute(null, window));
                    Assert.True(shell.CreateProject(new() { Name = "New", Title = "Lake", Region = "North" }, () => true));
                    Assert.Null(shell.ProcessingSummary);
                    Assert.False(MainWindow.CollapsePositions.CanExecute(null, window));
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
    public async Task ProcessingRoundTripAndResetPreserveOriginalSamplesAndSegmentBoundaries()
    {
        string input = Path.Combine(_folder.FullName, "pauses.gpx");
        string destination = Path.Combine(_folder.FullName, "project.vmsproj");
        string xml = Tracks("""
            <trk><trkseg>
              <trkpt lat='47.12345678901234' lon='-79'><ele>100</ele><time>2026-01-01T01:00:00Z</time></trkpt>
              <trkpt lat='47.12345678901234' lon='-79'><ele>101</ele><time>2026-01-01T01:00:02Z</time></trkpt>
              <trkpt lat='47' lon='-80'/><trkpt lat='47.12345678901234' lon='-79'/>
            </trkseg><trkseg><trkpt lat='47.12345678901234' lon='-79'/></trkseg><trkseg/></trk>
            """);
        await File.WriteAllTextAsync(input, xml);
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Trip", Region = "North" }, () => false));
        Assert.True(await shell.SaveProjectAsync(destination));
        Assert.True(await shell.ImportRecordingAsync(input), shell.SaveStatus);
        Assert.True(await shell.SaveProjectAsync(destination));
        var project = shell.Project!;
        var recording = project.Recording!;
        var raw = recording.Segments[0].Samples;
        Assert.Equal(0, recording.Distances.CumulativeMetres[0][1]);
        double total = recording.Distances.TotalMetres;
        Assert.Contains($"{total:N2} m", shell.ProcessingSummary);
        var managed = Path.Combine(_folder.FullName, Assert.Single(project.Assets.Values).RelativePath);
        byte[] original = await File.ReadAllBytesAsync(input);
        Assert.True(shell.CanCollapsePositions);
        shell.ResetProcessing();
        Assert.False(shell.HasUnsavedProject);

        shell.CollapsePositions();
        Assert.True(shell.HasUnsavedProject);
        Assert.Contains("4 of 5", shell.ProcessingSummary);
        Assert.Contains($"{total:N2} m", shell.ProcessingSummary);
        Assert.Equal(new[] { raw[0].Position, raw[2].Position, raw[3].Position }, project.DisplaySegment(0));
        Assert.Equal(raw[0].Position, Assert.Single(project.DisplaySegment(1)));
        Assert.Empty(project.DisplaySegment(2));
        var route = new RouteGeometry(project);
        var projection = new Core.Geography.ProjectProjection(new(17, Core.Geography.Hemisphere.North));
        var progress = route.PrepareProgress(projection, project.Theme.Current);
        var halfway = (recording.Distances.CumulativeMetres[0][2] + total) / 2;
        var travelled = Assert.IsType<Core.Rendering.RouteStroke>(
            Assert.Single(progress.Travelled(halfway, project.Theme.Current)));
        Assert.Equal(1, travelled.Tip!.Value.StartIndex);
        Assert.Equal(recording.Distances.PositionAt(halfway)!.Value.Project(projection), travelled.Tip.Value.Position);
        var stroke = Assert.Single(route.CreateStrokes(projection, new(255, 0, 0), 2));
        Assert.Equal(3, stroke.Points.Length);
        var legs = route.Legs().ToArray();
        Assert.Equal(3, legs.Length);
        Assert.Equal(legs[0].From, legs[0].To);
        Assert.All(legs, leg => Assert.Equal(0, leg.SegmentIndex));
        Assert.Same(recording, project.Recording);
        Assert.Equal(4, project.RouteSegments[0].Length);
        Assert.True(await shell.SaveProjectAsync(destination), shell.SaveStatus);
        using (var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(destination)))
        {
            Assert.Equal(4, json.RootElement.GetProperty("RouteSegments")[0].GetArrayLength());
            Assert.True(json.RootElement.GetProperty("Processing").GetProperty("CollapseRepeatedPositions").GetBoolean());
        }

        using (var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel())
        {
            Assert.True(await reader.OpenProjectAsync(destination, () => false, confirmReadOnly: () => true));
            Assert.False(reader.CanResetProcessing);
            reader.ResetProcessing();
            Assert.True(reader.Project!.Processing.CollapseRepeatedPositions);
        }
        Assert.True(await shell.OpenProjectAsync(destination, () => false), shell.OpenError);
        Assert.False(shell.HasUnsavedProject);
        Assert.True(shell.CanResetProcessing);
        var reopened = shell.Project!;
        Assert.Equal(3, reopened.DisplaySegment(0).Count());
        Assert.Equal(raw.ToArray(), reopened.Recording!.Segments[0].Samples.ToArray());
        reopened.Theme.SetOverrides(new() { RouteWidthPixels = 12 });
        shell.ResetProcessing();
        Assert.False(shell.CanResetProcessing);
        Assert.Contains("5 of 5", shell.ProcessingSummary);
        Assert.Equal(total, reopened.Recording.Distances.TotalMetres);
        Assert.Equal(12, reopened.Theme.Current.RouteWidthPixels);
        for (int i = 0; i < recording.Geometry.Length; i++)
            Assert.Equal(recording.Geometry[i].ToArray(), reopened.DisplaySegment(i));
        Assert.True(await shell.SaveProjectAsync(destination));
        Assert.True(await shell.OpenProjectAsync(destination, () => false));
        Assert.Equal(RouteProcessingSettings.Original, shell.Project!.Processing);
        Assert.Equal(original, await File.ReadAllBytesAsync(input));
        Assert.Equal(original, await File.ReadAllBytesAsync(managed));
    }

    [Fact]
    public async Task ImportIsTransactionalAndReopensFromVerifiedManagedCopy()
    {
        string path = Path.Combine(_folder.FullName, "recording.gpx");
        string destination = Path.Combine(_folder.FullName, "trip.vmsproj");
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new NewProjectViewModel { Name = "Lake", Region = "Ontario", Title = "Trip" }, () => false));
        Assert.False(shell.CanImport);
        Assert.True(await shell.SaveProjectAsync(destination));
        Assert.True(shell.CanImport);
        await File.WriteAllTextAsync(path, Fixture);
        Assert.False(await shell.ImportRecordingAsync(path, new CancellationToken(true)));
        Assert.Empty(shell.Project!.Sources.Records);
        Assert.Empty(shell.Project.Assets);
        Assert.False(shell.HasUnsavedProject);
        Assert.True(await shell.ImportRecordingAsync(path), shell.SaveStatus);
        Assert.True(shell.HasUnsavedProject);
        Assert.False(await shell.ImportRecordingAsync(path));
        Assert.Equal(3, shell.SegmentCount);
        Assert.True(shell.CanOpenMap);
        var warning = shell.RouteWarning;
        Assert.Contains("Possible jumps (1)", warning);
        Assert.Contains("points 1–2", warning);
        Assert.Equal(Fixture, await File.ReadAllTextAsync(path));
        var asset = Assert.Single(shell.Project.Assets.Values);
        Assert.Equal(SourceOrigin.UserRecording, Assert.Single(shell.Project.Sources.Records).Origin);
        string copy = Path.Combine(_folder.FullName, asset.RelativePath);
        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(copy));
        Assert.True(await shell.SaveProjectAsync(destination), shell.SaveStatus);
        File.Delete(path);
        Assert.True(await shell.OpenProjectAsync(destination, () => false), shell.OpenError);
        Assert.Equal(warning, shell.RouteWarning);
        Assert.Equal(asset.Id, shell.Project!.RecordingAssetId);
        Assert.Equal(302.75, shell.Project.Recording!.Segments[0].Samples[0].ElevationMetres);
        Assert.False(shell.HasUnsavedProject);
        await File.WriteAllTextAsync(copy, "changed");
        Assert.True(await shell.OpenProjectAsync(destination, () => false));
        Assert.Null(shell.Project!.Recording);
        Assert.False(shell.CanOpenMap);
        Assert.Null(shell.RouteWarning);
        Assert.Equal(3, shell.Project.RouteSegments.Length);
        Assert.Equal(AssetProblem.Changed, Assert.Single(shell.AssetIssues).Problem);
    }
}
