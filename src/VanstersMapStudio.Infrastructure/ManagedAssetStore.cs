using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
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

        var asset = await StoreAsync(files, limits, input, sourceId, kind, expected, token).ConfigureAwait(false);
        project.RegisterAsset(asset);
        return asset;
    }

    public static Task<ProjectAsset> StoreApprovedMapAsync(ProjectAssets files, ResourceLimits limits,
        Stream input, Guid sourceId, string digest, CancellationToken token)
    {
        if (!ContentHash.IsValid(digest)) throw new ArgumentException("Provide the approved map digest.", nameof(digest));
        return StoreAsync(files, limits, input, sourceId, AssetKind.Map, digest, token);
    }

    // Recording import commits metadata on the UI thread only after the entire copy succeeds.
    public static async Task<ProjectAsset> StoreIconAsync(ProjectAssets files, ResourceLimits limits,
        byte[] validatedBytes, Guid sourceId, CancellationToken token)
    {
        using var input = new MemoryStream(validatedBytes, writable: false);
        return await StoreAsync(files, limits, input, sourceId, AssetKind.Icon, null, token).ConfigureAwait(false);
    }

    internal static async Task<ProjectAsset> StoreAsync(ProjectAssets files, ResourceLimits limits, Stream input,
        Guid sourceId, AssetKind kind, string? expected, CancellationToken token)
    {
        var id = Guid.NewGuid();
        string path = kind switch
        {
            AssetKind.Gpx => $"Assets/Tracks/{id:N}.gpx",
            AssetKind.Icon => $"Assets/Icons/{id:N}.bin",
            _ => $"Assets/Maps/{id:N}.bin"
        };
        long? originalLength = input.CanSeek ? input.Length : null;
        using var limited = new LimitedInputStream(input, LimitKind(kind), limits);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[CopyBufferBytes];
        return await WriteAsync().ConfigureAwait(false);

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

    // Inspect all requested layers even if one fails, so every affected layer
    // can be reported and unrelated assets remain available for inspection.
    public async Task<AssetCheck> CheckLayersAsync(IEnumerable<AssetLayer> layers, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(layers);
        token.ThrowIfCancellationRequested();
        var issues = ImmutableArray.CreateBuilder<AssetIssue>();
        var verified = ImmutableArray.CreateBuilder<ExportLayer>();
        var results = new Dictionary<Guid, AssetProblem?>();
        var assets = project.Assets;
        foreach (var layer in layers)
        {
            token.ThrowIfCancellationRequested();
            if (!layer.IsVisible)
            {
                if (layer.IsOptional)
                    continue;
                throw new InvalidDataException($"Required layer “{layer.LayerName}” cannot be omitted.");
            }
            ArgumentException.ThrowIfNullOrWhiteSpace(layer.LayerName);
            if (!assets.TryGetValue(layer.AssetId, out var asset))
                throw new InvalidDataException($"Layer “{layer.LayerName}” has no registered project asset.");

            if (!results.TryGetValue(asset.Id, out var problem))
            {
                problem = await InspectAsync(asset, token).ConfigureAwait(false);
                results.Add(asset.Id, problem);
            }
            if (problem.HasValue)
                issues.Add(new AssetIssue(asset, layer.LayerName, problem.Value));
            else
                verified.Add(new ExportLayer(new LayerSource(layer.LayerName, asset.SourceId, true), asset.Sha256));
        }
        token.ThrowIfCancellationRequested();
        return new AssetCheck(issues.ToImmutable(), verified.ToImmutable());
    }

    private async Task<AssetProblem?> InspectAsync(ProjectAsset asset, CancellationToken token)
    {
        const int fileNotFound = 2, pathNotFound = 3;
        try
        {
            await using var input = await OpenMatchingAsync(asset, token).ConfigureAwait(false);
            return input == null ? AssetProblem.Changed : null;
        }
        catch (IOException error) when (error.InnerException is Win32Exception
            { NativeErrorCode: fileNotFound or pathNotFound })
        {
            return AssetProblem.Missing;
        }
        catch (InvalidDataException) { return AssetProblem.SizeLimit; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return AssetProblem.Unreadable;
        }
    }

    // Hash and consume the same open file so a path change cannot substitute
    // other bytes between verification and use. The caller owns the stream.
    public async Task<FileStream> OpenVerifiedAsync(Guid assetId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!project.Assets.TryGetValue(assetId, out var asset))
            throw new ArgumentException("Unknown project asset.", nameof(assetId));
        return await OpenMatchingAsync(asset, token).ConfigureAwait(false)
            ?? throw new InvalidDataException("Managed asset content has changed. Review the source before using it.");
    }

    private async Task<FileStream?> OpenMatchingAsync(ProjectAsset asset, CancellationToken token)
    {
        var input = files.OpenRead(asset.RelativePath);
        try
        {
            using var limited = new LimitedInputStream(input, LimitKind(asset.Kind), limits);
            if (input.Length != asset.ByteCount ||
                !Convert.ToHexString(await SHA256.HashDataAsync(limited, token).ConfigureAwait(false))
                    .Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                await input.DisposeAsync().ConfigureAwait(false);
                return null;
            }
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
