using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;

namespace VanstersMapStudio;

public sealed class OfflineMapStore(AdventureProject project, string folder, ResourceLimits limits)
{
    public async Task ImportAsync(string path, MapSource source, Func<FrameSize, RasterExtent> placement,
        CancellationToken token)
    {
        if (project.BaseMap != null || project.Sources.Find(source.Id) != null || source.Origin == SourceOrigin.UserRecording)
            throw new InvalidDataException("Choose a new map source for a project without an offline map.");
        source.Validate();
        var route = new RouteGeometry(project);
        var result = await Task.Run(async () =>
        {
            var bounds = route.GetBounds(token: token) ?? throw new InvalidDataException("Import a route first.");
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var size = ReadSize(input);
            var extent = placement(size);
            extent.Validate(bounds.Projection);
            if (extent.West > bounds.NorthEast.Easting || extent.East < bounds.SouthWest.Easting ||
                extent.South > bounds.NorthEast.Northing || extent.North < bounds.SouthWest.Northing)
                throw new InvalidDataException("The map misses the route bounds. Check its extent and UTM grid.");
            var (_, digest) = await DecodeAsync(input, size, token);
            input.Position = 0;
            using var files = new ProjectAssets(folder);
            var asset = await ManagedAssetStore.StoreApprovedMapAsync(files, limits, input, source.Id, digest, token);
            return (asset, bounds.Projection.Grid, map: new OfflineMap(asset.Id, extent, size.Width, size.Height));
        }, token);

        // The managed copy is committed. Publish all references on the project thread.
        project.Sources.Register(source);
        project.RegisterAsset(result.asset);
        project.AttachBaseMap(result.map, result.Grid);
        project.SetLayers(project.Layers with { Terrain = LayerDisplay.Full });
    }

    public Task<MapRaster> LoadAsync(OfflineMap map, CancellationToken token) => Task.Run(async () =>
    {
        using var files = new ProjectAssets(folder);
        var store = new ManagedAssetStore(project, files, limits);
        await using var input = await store.OpenVerifiedAsync(map.AssetId, token);
        return await DecodeVerifiedAsync(input, map, token);
    }, token);

    internal async Task<MapRaster> DecodeVerifiedAsync(Stream input, OfflineMap map, CancellationToken token)
    {
        var size = ReadSize(input);
        if (size != new FrameSize(map.Width, map.Height))
            throw new InvalidDataException("Offline map dimensions differ from the saved placement.");
        var (pixels, _) = await DecodeAsync(input, size, token, project.Assets[map.AssetId].Sha256);
        return new MapRaster(map.Extent.TopLeft, map.Extent.BottomRight, size,
            ImmutableCollectionsMarshal.AsImmutableArray(pixels));
    }

    private FrameSize ReadSize(Stream input)
    {
        limits.CheckFile(InputKind.Raster, input.Length);
        Span<byte> header = stackalloc byte[24];
        if (input.Length < header.Length || input.Length > Array.MaxLength)
            throw new InvalidDataException("Choose a complete PNG small enough for a single byte array.");
        input.ReadExactly(header);
        if (!header.StartsWith(IconDecoder.Signature) || !header[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("Choose a static PNG exported from your map application.");
        var size = new FrameSize(BinaryPrimitives.ReadInt32BigEndian(header[16..]),
            BinaryPrimitives.ReadInt32BigEndian(header[20..]));
        long bytes = limits.CheckRaster(size.Width, size.Height, FrameSize.BytesPerPixel);
        limits.AddCacheBytes(0, bytes);
        if (bytes > Array.MaxLength) throw new InvalidDataException("Reduce the map dimensions for a single BGRA image.");
        return size;
    }

    private async Task<(byte[] Pixels, string Digest)> DecodeAsync(Stream input, FrameSize size, CancellationToken token,
        string? verifiedDigest = null)
    {
        input.Position = 0;
        byte[] encoded = new byte[checked((int)input.Length)];
        await input.ReadExactlyAsync(encoded, token);
        token.ThrowIfCancellationRequested();
        string digest = verifiedDigest ?? Convert.ToHexString(SHA256.HashData(encoded));
        // Compact the private buffer in place. The managed copy uses the untouched file.
        using var clean = new MemoryStream(encoded);
        IconDecoder.ValidatePng(encoded, limits, token, clean, map: true);
        var decoder = new PngBitmapDecoder(clean, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var image = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Pbgra32, null, 0);
        if (image.PixelWidth != size.Width || image.PixelHeight != size.Height)
            throw new InvalidDataException("Unexpected decoded PNG dimensions.");
        token.ThrowIfCancellationRequested();
        byte[] pixels = new byte[size.ByteCount];
        image.CopyPixels(pixels, size.Stride, 0);
        token.ThrowIfCancellationRequested();
        for (int i = 3; i < pixels.Length; i += FrameSize.BytesPerPixel)
            if (pixels[i] != 0) return (pixels, digest);
        throw new InvalidDataException("The map is fully transparent. Export visible map layers to PNG.");
    }
}
