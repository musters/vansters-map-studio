using System;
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
        Converters = { new JsonStringEnumConverter<AdventureActivity>() }
    };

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
        return Task.Run(async () =>
        {
            string folder = Path.GetDirectoryName(path)!;
            using var files = new ProjectAssets(folder);
            var store = new ManagedAssetStore(project, files, limits);
            foreach (var asset in document.Assets)
            {
                await using var verified = await store.OpenVerifiedAsync(asset.Id, token).ConfigureAwait(false);
            }

            string stage = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
            bool created = false;
            try
            {
                string digest;
                await using (var output = new ProjectOutput(stage, limits))
                {
                    created = true;
                    await JsonSerializer.SerializeAsync(output, document, Options, token).ConfigureAwait(false);
                    await output.FlushAsync(token).ConfigureAwait(false);
                    limits.CheckFile(InputKind.Project, output.Length);
                    output.Position = 0;
                    digest = await HashAsync(output, token).ConfigureAwait(false);
                }
                if (previous != null)
                {
                    await using var current = File.OpenRead(path);
                    using var bounded = new LimitedInputStream(current, InputKind.Project, limits);
                    if (await HashAsync(bounded, token).ConfigureAwait(false) != previous.Sha256)
                        throw new IOException("Project changed on disk.");
                }
                token.ThrowIfCancellationRequested();
                File.Move(stage, path, overwrite: previous != null);
                created = false;
                return new SavedProjectFile(path, digest);
            }
            finally
            {
                if (created) File.Delete(stage);
            }
        }, token);
    }

    private static async Task<string> HashAsync(Stream input, CancellationToken token) =>
        Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));

    private sealed class ProjectOutput(string path, ResourceLimits limits)
        : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 4096, FileOptions.Asynchronous)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            limits.CheckFile(InputKind.Project, checked(Position + buffer.Length));
            return base.WriteAsync(buffer, token);
        }
    }
}
