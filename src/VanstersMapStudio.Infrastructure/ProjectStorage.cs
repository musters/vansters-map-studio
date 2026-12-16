using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Infrastructure;

// Keep the file schema explicit. Neither application settings nor the selected
// folder or last-save receipt belongs to a portable project.
internal sealed record ProjectDocument(
    int Version, string Name, AdventureActivity Activity, string Title, string Region, DateOnly? Date,
    ProjectGrid? Grid, ImmutableArray<ImmutableArray<Wgs84Point>> RouteSegments,
    ProjectTheme Theme, ImmutableArray<MapSource> Sources, ImmutableArray<ProjectAsset> Assets,
    ImmutableArray<CommercialUseApproval> Approvals)
{
    internal const int CurrentVersion = 1;

    internal static ProjectDocument Capture(AdventureProject project) => new(
        CurrentVersion, project.Name, project.Activity, project.Title, project.Region, project.Date,
        project.Grid, project.RouteSegments, new ProjectTheme(project.Theme.Defaults, project.Theme.Overrides),
        project.Sources.Records, [.. project.Assets.Values.OrderBy(asset => asset.Id)],
        project.CommercialUse.Approvals);
}

[SupportedOSPlatform("windows")]
public sealed class ProjectStorage : IProjectStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<AdventureActivity>() }
    };

    private readonly Action<FileStream>? _afterWrite;

    public ProjectStorage() { }
    internal ProjectStorage(Action<FileStream> afterWrite) => _afterWrite = afterWrite;

    public bool CanOpenProjects => false;

    public Task<SavedProjectFile> SaveAsync(AdventureProject project, string destination, ResourceLimits limits,
        SavedProjectFile? previous = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(destination) ||
            !string.Equals(Path.GetExtension(destination), ".vmsproj", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(destination).Length <= ".vmsproj".Length || destination.AsSpan(2).Contains(':'))
            throw new ArgumentException("Choose a full path ending in .vmsproj.", nameof(destination));
        string path = Path.GetFullPath(destination);
        if (previous != null && previous.Path != path)
            throw new ArgumentException("Save must use the current project file.", nameof(destination));

        var document = ProjectDocument.Capture(project);
        return Task.Run(() => PublishAsync(path, previous, limits,
            output => JsonSerializer.SerializeAsync(output, document, Options, token), token), token);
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
            using var bounded = new LimitedInputStream(input, InputKind.Project, limits);
            string destination = Path.Combine(Path.GetDirectoryName(path)!, $"Recovered-{Guid.NewGuid():N}.vmsproj");
            // Preserve both the interrupted file and the last user save.
            return await PublishAsync(destination, null, limits,
                output => bounded.CopyToAsync(output, token), token).ConfigureAwait(false);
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
            var document = await JsonSerializer.DeserializeAsync<ProjectDocument>(output, Options, token)
                .ConfigureAwait(false) ?? throw new InvalidDataException("Empty project document.");
            var project = Validate(document, limits);
            output.Position = 0;
            string digest = await HashAsync(output, token).ConfigureAwait(false);
            if (digest != expected)
                throw new InvalidDataException("Staged project bytes differ from the submitted document.");

            var store = new ManagedAssetStore(project, files, limits);
            foreach (var asset in document.Assets)
                pinned.Add(await store.OpenVerifiedAsync(asset.Id, token).ConfigureAwait(false));

            if (previous != null)
            {
                await using var current = File.OpenRead(path);
                using var bounded = new LimitedInputStream(current, InputKind.Project, limits);
                if (await HashAsync(bounded, token).ConfigureAwait(false) != previous.Sha256)
                    throw new IOException("Project changed on disk.");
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

    private static AdventureProject Validate(ProjectDocument document, ResourceLimits limits)
    {
        if (document.Version != ProjectDocument.CurrentVersion)
            throw new InvalidDataException("Unsupported staged project version.");
        var project = new AdventureProject(document.Name, document.Activity, document.Title, document.Region,
            document.Date, document.Grid);
        long samples = 0;
        foreach (var segment in document.RouteSegments)
        {
            samples = limits.AddSamples(samples, segment.Length);
            foreach (var point in segment)
                if (point.Longitude is < -180 or > 180 || point.Latitude is < -90 or > 90)
                    throw new InvalidDataException("Invalid staged route coordinates.");
        }
        foreach (var source in document.Sources)
            project.Sources.Register(source);
        foreach (var asset in document.Assets)
            project.RegisterAsset(asset);
        _ = new CommercialUseReviews(document.Approvals);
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
