using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Infrastructure;

// The project session owns the root handle. Importers own the selected input
// streams and supply the digest of the exact map content approved for copying.
[SupportedOSPlatform("windows")]
public sealed class ManagedAssetStore(AdventureProject project, ProjectAssets files, ResourceLimits limits)
{
    private const int CopyBufferBytes = 64 * 1024;

    public Task<ProjectAsset> CopyGpxAsync(Stream input, Guid sourceId, CancellationToken token = default) =>
        CopyAsync(input, sourceId, AssetKind.Gpx, null, token);

    public Task<ProjectAsset> CopyApprovedMapAsync(Stream input, Guid sourceId, string approvedSha256,
        CancellationToken token = default)
    {
        if (!ContentHash.IsValid(approvedSha256))
            throw new ArgumentException("Provide the SHA-256 digest of the approved map.", nameof(approvedSha256));
        return CopyAsync(input, sourceId, AssetKind.Map, approvedSha256, token);
    }

    private async Task<ProjectAsset> CopyAsync(Stream input, Guid sourceId, AssetKind kind,
        string? expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead || (input.CanSeek && input.Position != 0))
            throw new ArgumentException("Open the source for reading from the beginning.", nameof(input));
        if (project.Sources.Find(sourceId) == null)
            throw new ArgumentException("Register the asset source before copying.", nameof(sourceId));

        var id = Guid.NewGuid();
        string path = kind == AssetKind.Gpx ? $"Assets/Tracks/{id:N}.gpx" : $"Assets/Maps/{id:N}.bin";
        long? originalLength = input.CanSeek ? input.Length : null;
        using var limited = new LimitedInputStream(input, LimitKind(kind), limits);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[CopyBufferBytes];
        var asset = await WriteAsync().ConfigureAwait(false);
        project.RegisterAsset(asset);
        return asset;

        async Task<ProjectAsset> WriteAsync()
        {
            await using var output = files.CreatePending(path);
            long bytes = 0;
            int count;
            while ((count = await limited.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                bytes += count;
            }

            if (bytes == 0)
                throw new InvalidDataException("Select a nonempty source file.");
            if (originalLength.HasValue && originalLength != bytes)
                throw new InvalidDataException("Source length changed during the copy. Select the file again.");
            string digest = Convert.ToHexString(hash.GetHashAndReset());
            if (expected != null && !digest.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Map content differs from the approved version. Review the selected file again.");

            await output.FlushAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            ProjectAssets.Commit(output);
            return new ProjectAsset(id, kind, sourceId, path, bytes, digest);
        }
    }

    // Hash and consume the same open file so a path change cannot substitute
    // other bytes between verification and use. The caller owns the stream.
    public async Task<FileStream> OpenVerifiedAsync(Guid assetId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!project.Assets.TryGetValue(assetId, out var asset))
            throw new ArgumentException("Unknown project asset.", nameof(assetId));
        var input = files.OpenRead(asset.RelativePath);
        try
        {
            using var limited = new LimitedInputStream(input, LimitKind(asset.Kind), limits);
            if (input.Length != asset.ByteCount ||
                !Convert.ToHexString(await SHA256.HashDataAsync(limited, token).ConfigureAwait(false))
                    .Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Managed asset content has changed. Review the source before using it.");
            input.Position = 0;
            return input;
        }
        catch
        {
            await input.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static InputKind LimitKind(AssetKind kind) =>
        kind == AssetKind.Gpx ? InputKind.Gpx : InputKind.Raster;
}
