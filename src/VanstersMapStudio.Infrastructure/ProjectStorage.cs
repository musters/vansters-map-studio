using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Infrastructure;

[SupportedOSPlatform("windows")]
public sealed class ProjectStorage : IProjectStorage
{
    private readonly Action<FileStream>? _afterWrite;

    public ProjectStorage() { }
    internal ProjectStorage(Action<FileStream> afterWrite) => _afterWrite = afterWrite;

    public bool CanOpenProjects => true;

    public IDisposable? TryAcquireWriter(string path) => TryReserve(ProjectPath(path), "Writer");

    // Only the creator owns the reservation. Windows releases the named object
    // when the last handle closes, including on process termination.
    private static IDisposable? TryReserve(string path, string scope)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant());
        string key = Convert.ToHexString(SHA256.HashData(bytes));
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset,
            $@"Global\VanstersMapStudio.{scope}.{key}", out bool created);
        if (created)
            return handle;

        handle.Dispose();
        return null;
    }

    public Task<OpenedProject> OpenAsync(string path, ResourceLimits limits, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string fullPath = ProjectPath(path);
        return Task.Run(async () =>
        {
            // Retain the same read handle for validation and the next save's conflict check.
            await using var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var document = await ProjectSchema.ReadAsync(input, limits, token).ConfigureAwait(false);
            var project = Restore(document, token);
            input.Position = 0;
            string digest = await HashAsync(input, token).ConfigureAwait(false);
            using var files = new ProjectAssets(Path.GetDirectoryName(fullPath)!);
            var store = new ManagedAssetStore(project, files, limits);
            var layers = project.Assets.Values.OrderBy(asset => asset.RelativePath, StringComparer.Ordinal)
                .Select(asset => new AssetLayer(asset.Id,
                    $"{(asset.Id == project.ReferenceAssetId ? "Reference GPX" : asset.Kind == AssetKind.Gpx ? "GPX" : asset.Kind.ToString())} · {project.Sources.Find(asset.SourceId)!.Provider}"));
            var check = await store.CheckLayersAsync(layers, token).ConfigureAwait(false);
            if (project.RecordingAssetId is Guid id && !check.Issues.Any(issue => issue.Asset.Id == id))
            {
                await using var original = await store.OpenVerifiedAsync(id, token).ConfigureAwait(false);
                var recording = GpxReader.Read(original, limits, token);
                if (document.SegmentOrder is { } order)
                    recording = recording.Reorder(order, token);
                if (recording.Geometry.Length != project.RouteSegments.Length ||
                    recording.Geometry.Where((segment, index) =>
                        !segment.AsSpan().SequenceEqual(project.RouteSegments[index].AsSpan())).Any())
                    throw new InvalidDataException("Recorded GPX does not match the saved route.");
                project.AttachRecording(id, recording);
            }
            return new OpenedProject(project, new SavedProjectFile(fullPath, digest), document.WasMigrated, check.Issues);
        }, token);
    }

    private static string ProjectPath(string destination)
    {
        if (!Path.IsPathFullyQualified(destination) ||
            !string.Equals(Path.GetExtension(destination), ".vmsproj", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(destination).Length <= ".vmsproj".Length || destination.AsSpan(2).Contains(':'))
            throw new ArgumentException("Choose a full path ending in .vmsproj.", nameof(destination));
        return Path.GetFullPath(destination);
    }

    public Task<SavedProjectFile> SaveAsync(AdventureProject project, string destination, ResourceLimits limits,
        SavedProjectFile? previous = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string path = ProjectPath(destination);
        if (previous != null && previous.Path != path)
            throw new ArgumentException("Save must use the current project file.", nameof(destination));

        var document = ProjectDocument.Capture(project);
        return Task.Run(() => PublishAsync(path, previous, limits,
            output => ProjectSchema.WriteAsync(output, document, token), token), token);
    }

    public Task<SavedProjectFile> RecoverAsync(string pendingPath, ResourceLimits limits,
        CancellationToken token = default)
    {
        if (!Path.IsPathFullyQualified(pendingPath) || !pendingPath.EndsWith(".pending", StringComparison.OrdinalIgnoreCase)
            || pendingPath.AsSpan(2).Contains(':'))
            throw new ArgumentException("Select a pending project save.", nameof(pendingPath));
        string path = Path.GetFullPath(pendingPath);
        string stem = Path.GetFileNameWithoutExtension(path);
        if (!Guid.TryParseExact(Path.GetExtension(stem).TrimStart('.'), "N", out _) ||
            !Path.GetFileNameWithoutExtension(stem).EndsWith(".vmsproj", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select a pending project save.", nameof(pendingPath));

        return Task.Run(async () =>
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Select an ordinary pending file.");
            await using var input = File.OpenRead(path);
            var document = await ProjectSchema.ReadAsync(input, limits, token).ConfigureAwait(false);
            string destination = Path.Combine(Path.GetDirectoryName(path)!, $"Recovered-{Guid.NewGuid():N}.vmsproj");
            // Preserve the exact staged bytes when no migration is needed.
            input.Position = 0;
            using var bounded = new LimitedInputStream(input, InputKind.Project, limits);
            return await PublishAsync(destination, null, limits, output => document.WasMigrated
                ? ProjectSchema.WriteAsync(output, document, token)
                : bounded.CopyToAsync(output, token), token).ConfigureAwait(false);
        }, token);
    }

    private async Task<SavedProjectFile> PublishAsync(string path, SavedProjectFile? previous,
        ResourceLimits limits, Func<FileStream, Task> write, CancellationToken token)
    {
        string stage = $"{path}.{Guid.NewGuid():N}.pending";
        using var files = new ProjectAssets(Path.GetDirectoryName(path)!);
        var pinned = new List<FileStream>();
        bool created = false;
        try
        {
            using var written = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var output = new ProjectOutput(stage, limits, written);
            created = true;
            await write(output).ConfigureAwait(false);
            string expected = Convert.ToHexString(written.GetHashAndReset());
            _afterWrite?.Invoke(output);
            output.Flush(flushToDisk: true);
            limits.CheckFile(InputKind.Project, output.Length);
            output.Position = 0;
            var document = await ProjectSchema.ReadAsync(output, limits, token).ConfigureAwait(false);
            var project = Restore(document, token);
            output.Position = 0;
            string digest = await HashAsync(output, token).ConfigureAwait(false);
            if (digest != expected)
                throw new InvalidDataException("Staged project bytes differ from the submitted document.");

            var store = new ManagedAssetStore(project, files, limits);
            foreach (var asset in document.Assets)
                pinned.Add(await store.OpenVerifiedAsync(asset.Id, token).ConfigureAwait(false));

            // Serialize final validation and publication even for non-UI callers.
            using var publication = TryReserve(path, "Publish") ?? throw new IOException("Another save is in progress.");
            if (previous != null)
            {
                // Windows requires the destination handle closed before replacement.
                await using var current = File.OpenRead(path);
                using var bounded = new LimitedInputStream(current, InputKind.Project, limits);
                if (await HashAsync(bounded, token).ConfigureAwait(false) != previous.Sha256)
                    throw new ProjectConflictException();
                current.Position = 0;
                // Even a matching receipt must never authorize a downgrade.
                _ = await ProjectSchema.ReadAsync(current, limits, token).ConfigureAwait(false);
            }

            // The staged file permits rename but no other reader or writer.
            token.ThrowIfCancellationRequested();
            File.Move(stage, path, overwrite: previous != null);
            created = false;
            return new SavedProjectFile(path, digest);
        }
        finally
        {
            foreach (var stream in pinned)
                stream.Dispose();
            if (created) File.Delete(stage);
        }
    }

    private static AdventureProject Restore(ProjectDocument document, CancellationToken token)
    {
        if (document.Version != ProjectDocument.CurrentVersion)
            throw new InvalidDataException("Unsupported project version.");
        var project = new AdventureProject(document.Name, document.Activity, document.Title, document.Region,
            document.Date, document.Grid, document.ProjectId)
        {
            Theme = document.Theme,
            RouteSegments = document.RouteSegments,
            CommercialUse = new CommercialUseReviews(document.Approvals)
        };
        var projection = project.Grid == null ? null : new ProjectProjection(project.Grid);
        foreach (var segment in document.RouteSegments)
        {
            foreach (var point in segment)
            {
                token.ThrowIfCancellationRequested();
                if (!double.IsFinite(point.Longitude) || !double.IsFinite(point.Latitude) ||
                    point.Longitude is < -180 or > 180 || point.Latitude is < -90 or > 90)
                    throw new InvalidDataException("Invalid route coordinates.");
                if (projection != null)
                {
                    try { projection.Project(point); }
                    catch (ArgumentException error)
                    {
                        throw new InvalidDataException("Route coordinates fall outside the saved UTM grid.", error);
                    }
                }
            }
        }
        project.SetMargins(document.Margins);
        project.SetOutput(document.IntroSeconds, document.Preset, document.CustomPhases, document.Easing);
        project.SetLayers(document.Layers);
        if (document.Labels is { } labels)
        {
            try
            {
                if (!labels.Places.IsEmpty && projection == null)
                    labels.Validate(new RouteGeometry(project).GetBounds(token: token)?.Projection);
                project.SetLabels(labels);
            }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid map labels.", error); }
        }
        foreach (var source in document.Sources)
            project.Sources.Register(source);
        foreach (var asset in document.Assets)
            project.RegisterAsset(asset);
        project.SelectIcon(document.IconAssetId);
        if (document.BaseMap is { } map)
            project.AttachBaseMap(map, project.Grid ?? throw new InvalidDataException("Offline maps need a saved UTM grid."));
        if (document.RecordingAssetId is Guid recordingId)
            project.AttachRecording(recordingId, null, document.SegmentOrder);
        if (document.ReferenceAssetId is Guid referenceId)
            project.AttachReference(referenceId, document.ReferencePermission);
        else if (document.ReferencePermission != null)
            throw new InvalidDataException("Missing reference GPX for the saved preview permission.");
        if (document.Processing != null)
        {
            if (document.RecordingAssetId == null)
                throw new InvalidDataException("Route processing requires a recorded GPX reference.");
            project.SetProcessing(document.Processing);
        }
        project.RestoreLandmarks(document.Landmarks, token);
        project.RestoreMinimaps(document.Minimaps, token);
        return project;
    }

    private static async Task<string> HashAsync(Stream input, CancellationToken token) =>
        Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));

    private sealed class ProjectOutput(string path, ResourceLimits limits, IncrementalHash written)
        : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Delete,
            bufferSize: 4096, FileOptions.Asynchronous)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            limits.CheckFile(InputKind.Project, checked(Position + buffer.Length));
            written.AppendData(buffer.Span);
            return base.WriteAsync(buffer, token);
        }
    }
}
