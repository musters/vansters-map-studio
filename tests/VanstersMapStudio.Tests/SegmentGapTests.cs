using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class SegmentGapTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Route gaps ");
    private readonly ProjectProjection _projection = new(new ProjectGrid(18, Hemisphere.North));
    private static readonly Rgba Ink = new(240, 70, 50);
    public void Dispose() => _folder.Delete(true);

    [Theory]
    [InlineData("</trkseg><trkseg>")]
    [InlineData("</trkseg></trk><trk><trkseg>")]
    [InlineData("</trkseg><trkseg/><trkseg><trkpt lon='-75' lat='0'/></trkseg><trkseg>")]
    public async Task ImportedGapsHaveNeitherPixelsNorTravelAfterReopening(string gap)
    {
        string source = Path.Combine(_folder.FullName, "segments.gpx");
        string path = Path.Combine(_folder.FullName, "segments.vmsproj");
        await File.WriteAllTextAsync(source, $"""
            <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1" creator="Fixture">
              <trk><trkseg>
                <trkpt lat="0" lon="-75.001"/><trkpt lat="0" lon="-75.0005"/>
                {gap}
                <trkpt lat="0" lon="-74.9995"/><trkpt lat="0" lon="-74.999"/>
              </trkseg></trk>
            </gpx>
            """);
        var limits = new ResourceLimits(new AppSettings());
        var project = new AdventureProject("Gaps", AdventureActivity.Hiking, "Trail", "Test", grid: _projection.Grid);
        project.ImportRecording(await new RecordingImporter().ImportAsync(source, _folder.FullName,
            project.Grid, limits, CancellationToken.None));
        var storage = new ProjectStorage();
        await storage.SaveAsync(project, path, limits);
        var reopened = (await storage.OpenAsync(path, limits)).Project;
        var route = new RouteGeometry(reopened);

        var legs = route.Legs().ToArray();
        Assert.Equal(2, legs.Length);
        Assert.Equal(0, legs[0].SegmentIndex);
        Assert.Equal(reopened.RouteSegments.Length - 1, legs[1].SegmentIndex);
        var distances = reopened.Recording!.Distances;
        Assert.Equal(111.319490793, distances.TotalMetres, 6);
        Assert.Equal(distances.CumulativeMetres[0][1], distances.CumulativeMetres[^1][0]);

        var strokes = route.CreateStrokes(_projection, Ink, 4);
        Assert.Equal(2, strokes.Length);
        double boundary = distances.CumulativeMetres[0][^1];
        Assert.Equal(strokes[0].Points[^1], distances.PositionAt(boundary)!.Value.Project(_projection));
        Assert.Equal(strokes[1].Points[0], distances.PositionAt(Math.BitIncrement(boundary))!.Value.Project(_projection));
        var size = new FrameSize(256, 64);
        var frame = new byte[size.ByteCount];
        var camera = new FrameCamera(_projection.Project(new Wgs84Point(-75, 0)), 1);
        new Direct2DFrameRenderer().Render(new FrameScene(default, [.. strokes]), camera, size,
            new FrameState(0, []), frame);
        byte Alpha(int x, int y) => frame[y * size.Stride + x * FrameSize.BytesPerPixel + 3];
        Assert.Equal(255, Alpha(44, 32));
        Assert.Equal(255, Alpha(212, 32));
        for (int y = 0; y < size.Height; y++)
            for (int x = 80; x < 176; x++)
                Assert.Equal(0, Alpha(x, y));
    }

    [Fact]
    public void IsolatedSamplesCannotBecomeLegsOrStrokes()
    {
        var project = new AdventureProject("Stops", AdventureActivity.Hiking, "Stops", "Test")
        {
            RouteSegments = [[], [new(-75, 0)], [new(-75.001, 0)], []]
        };
        var route = new RouteGeometry(project);
        Assert.Empty(route.Legs());
        Assert.Empty(route.CreateStrokes(_projection, Ink, 4));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => route.Legs(cancelled).ToArray());
        Assert.Throws<OperationCanceledException>(() => route.CreateStrokes(_projection, Ink, 4, cancelled));
    }
}
