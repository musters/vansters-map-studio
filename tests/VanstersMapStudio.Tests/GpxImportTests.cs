using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class GpxImportTests : IDisposable, IPreviewService, IExportService
{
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
        Assert.Null(shell.RouteWarning);
        Assert.Equal(3, shell.Project.RouteSegments.Length);
        Assert.Equal(AssetProblem.Changed, Assert.Single(shell.AssetIssues).Problem);
    }
}
