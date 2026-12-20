using System;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Infrastructure;

[SupportedOSPlatform("windows")]
public sealed class ReferenceRouteStore(AdventureProject project, string folder, ResourceLimits limits)
{
    public async Task ImportAsync(string path, MapSource source, CancellationToken token)
    {
        source.Validate();
        if (source.Origin != SourceOrigin.ThirdParty || project.Sources.Find(source.Id) != null ||
            project.ReferenceAssetId != null)
            throw new InvalidDataException("The reference needs a separate third-party source and asset.");
        var recording = new RouteGeometry(project);
        var asset = await Task.Run(async () =>
        {
            var bounds = recording.GetBounds(token: token) ?? throw new InvalidDataException("Import your recording first.");
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            GpxReader.ReadReference(input, bounds.Projection, limits, token);
            input.Position = 0;
            using var files = new ProjectAssets(folder);
            return await ManagedAssetStore.StoreAsync(files, limits, input, source.Id, AssetKind.Gpx, null, token);
        }, token);

        // Publish only after committing the original bytes, even if cancellation races completion.
        project.Sources.Register(source);
        project.RegisterAsset(asset);
        project.AttachReference(asset.Id, null);
    }

    public Task<ImmutableArray<ImmutableArray<MapPoint>>> LoadAsync(Guid id, ProjectProjection projection,
        CancellationToken token) => Task.Run(async () =>
    {
        if (project.ReferenceAssetId != id || project.ReferencePermission == null)
            throw new InvalidDataException("Review the reference licence before displaying the route.");
        using var files = new ProjectAssets(folder);
        var store = new ManagedAssetStore(project, files, limits);
        await using var input = await store.OpenVerifiedAsync(id, token);
        return DecodeVerified(input, projection, token);
    }, token);

    public ImmutableArray<ImmutableArray<MapPoint>> DecodeVerified(Stream input, ProjectProjection projection,
        CancellationToken token) => GpxReader.ReadReference(input, projection, limits, token);
}
