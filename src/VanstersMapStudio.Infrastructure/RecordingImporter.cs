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
    public Task<RecordingImport> ImportAsync(string path, string projectFolder, ProjectGrid? grid,
        ResourceLimits limits, CancellationToken token) => Task.Run(async () =>
    {
        // Deny writes and replacement between validation and copying the original.
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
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
    }, token);
}
