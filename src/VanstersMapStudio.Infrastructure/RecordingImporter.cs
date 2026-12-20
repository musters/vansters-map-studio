using System;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Infrastructure;

[SupportedOSPlatform("windows")]
public sealed class RecordingImporter : IRecordingImporter
{
    public async Task<RecordingImport> ImportAsync(string path, string projectFolder, ProjectGrid? grid,
        ResourceLimits limits, CancellationToken token) =>
        await ReviewAsync(path, projectFolder, grid, limits, _ => Task.FromResult(true), token)
            ?? throw new InvalidOperationException("Recording import was declined.");

    public async Task<RecordingImport?> ReviewAsync(string path, string projectFolder, ProjectGrid? grid,
        ResourceLimits limits, Func<RecordedGpx, Task<bool>> review, CancellationToken token)
    {
        // Hold the same read handle through review. No managed file exists until confirmation.
        await using var input = await Task.Run(() =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), token);
        var recording = await Task.Run(() => Read(input, grid, limits, token), token);
        if (!await review(recording)) return null;
        return await Task.Run(() => CopyAsync(input, projectFolder, recording, limits, token), token);
    }

    private static RecordedGpx Read(Stream input, ProjectGrid? grid, ResourceLimits limits, CancellationToken token)
    {
        var recording = GpxReader.Read(input, limits, token);
        if (grid != null)
        {
            var projection = new ProjectProjection(grid);
            foreach (var segment in recording.Geometry)
                foreach (var point in segment)
                {
                    token.ThrowIfCancellationRequested();
                    projection.Project(point);
                }
        }
        return recording;
    }

    private static async Task<RecordingImport> CopyAsync(Stream input, string projectFolder, RecordedGpx recording,
        ResourceLimits limits, CancellationToken token)
    {
        var source = new MapSource
        {
            Id = Guid.NewGuid(), Origin = SourceOrigin.UserRecording, Provider = "User recording",
            DatasetVersion = "GPX " + recording.Version, AcquiredOn = DateOnly.FromDateTime(DateTime.UtcNow),
            Licence = "Personal recording", Attribution = "Recorded by user", PermittedUse = "User's own recording"
        };
        input.Position = 0;
        using var files = new ProjectAssets(projectFolder);
        var asset = await ManagedAssetStore.StoreAsync(files, limits, input, source.Id, AssetKind.Gpx, null, token)
            .ConfigureAwait(false);
        return new RecordingImport(recording, source, asset);
    }
}
