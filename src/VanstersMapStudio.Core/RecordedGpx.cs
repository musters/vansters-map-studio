using System;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public readonly record struct RecordedSample(Wgs84Point Position, double? ElevationMetres, DateTimeOffset? TimeUtc);
public sealed record RecordedSegment(int TrackIndex, ImmutableArray<RecordedSample> Samples)
{
    public int SourceNumber { get; init; }
}
public sealed record RecordedGpx(string Version, int TrackCount, ImmutableArray<RecordedSegment> Segments,
    ImmutableArray<ImmutableArray<Wgs84Point>> Geometry, int SampleCount, RouteReview Review, RouteDistances Distances)
{
    // Zero-based GPX file indices in playback order. Empty denotes file order.
    public ImmutableArray<int> SourceOrder { get; init; } = [];
}
public sealed record RecordingImport(RecordedGpx Recording, MapSource Source, ProjectAsset Asset);

public interface IRecordingImporter
{
    Task<RecordingImport?> ReviewAsync(string path, string projectFolder, ProjectGrid? grid,
        ResourceLimits limits, Func<RecordedGpx, Task<bool>> review, CancellationToken token);

    Task<RecordingImport> ImportAsync(string path, string projectFolder, ProjectGrid? grid,
        ResourceLimits limits, CancellationToken token);
}
