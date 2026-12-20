using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;

namespace VanstersMapStudio;

public sealed record IconRights(bool Original, string Creator, string Licence, string Credit, string PermittedUse);

public sealed class IconStore(AdventureProject project, string folder, ResourceLimits limits)
{
    public Guid? Selected => project.IconAssetId;
    public string? Creator => Selected is Guid id ? project.Sources.Find(project.Assets[id].SourceId)?.Provider : null;
    public void UseBuiltIn() => project.SelectIcon(null);

    public async Task<IconImage> ImportAsync(string path, IconRights rights, CancellationToken token)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".svg")) throw new InvalidDataException("Select a PNG or SVG icon.");
        var source = new MapSource
        {
            Id = Guid.NewGuid(), Origin = rights.Original ? SourceOrigin.OriginalArtwork : SourceOrigin.ThirdParty,
            Provider = rights.Creator.Trim(), Licence = rights.Licence.Trim(), Attribution = rights.Credit.Trim(),
            PermittedUse = rights.PermittedUse.Trim(), DatasetVersion = extension == ".png" ? "PNG" : "SVG",
            AcquiredOn = DateOnly.FromDateTime(DateTime.UtcNow)
        };
        if (source.Provider.Length == 0 || source.Licence.Length == 0 ||
            source.Attribution.Length == 0 || source.PermittedUse.Length == 0)
            throw new InvalidDataException("Enter the creator, licence, credit and permitted use.");
        var result = await Task.Run(async () =>
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] bytes = Read(input);
            var image = IconDecoder.Decode(bytes, limits, token, extension == ".svg");
            token.ThrowIfCancellationRequested();
            using var files = new ProjectAssets(folder);
            var asset = await ManagedAssetStore.StoreIconAsync(files, limits, bytes, source.Id, token);
            return (asset, image);
        }, token);
        token.ThrowIfCancellationRequested();
        project.Sources.Register(source);
        project.RegisterAsset(result.asset);
        project.SelectIcon(result.asset.Id);
        return result.image;
    }

    public Task<IconImage> LoadAsync(Guid id, CancellationToken token) => Task.Run(async () =>
    {
        var asset = project.Assets[id];
        if (asset.Kind != AssetKind.Icon) throw new InvalidDataException("Invalid icon asset.");
        CheckLength(asset.ByteCount);
        using var files = new ProjectAssets(folder);
        var store = new ManagedAssetStore(project, files, limits);
        await using var input = await store.OpenVerifiedAsync(id, token);
        return DecodeVerified(input, token);
    }, token);

    internal IconImage DecodeVerified(Stream input, CancellationToken token) =>
        IconDecoder.Decode(Read(input), limits, token);

    private byte[] Read(Stream input)
    {
        CheckLength(input.Length);
        var data = new byte[checked((int)input.Length)];
        input.ReadExactly(data);
        return data;
    }

    private void CheckLength(long bytes)
    {
        const long maxBytes = 4 * ResourceLimits.BytesPerMiB;
        if (bytes <= 0 || bytes > maxBytes) throw new InvalidDataException("Select a nonempty icon up to 4 MiB.");
        limits.CheckFile(InputKind.Raster, bytes);
    }
}
