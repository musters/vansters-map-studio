using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ManagedAssetStoreTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("Managed assets ");
    private readonly AdventureProject _project = new("Test", AdventureActivity.Hiking, "Loop", "North");
    private readonly MapSource _track = CommercialUseTests.Sample() with { Origin = SourceOrigin.UserRecording };
    private readonly MapSource _map = CommercialUseTests.Sample();
    private readonly ResourceLimits _limits = new(new AppSettings(GpxMiB: 1, RasterMiB: 2));
    private string Root => Path.Combine(_temp.FullName, "Project");

    public ManagedAssetStoreTests()
    {
        Directory.CreateDirectory(Root);
        _project.Sources.Register(_track);
        _project.Sources.Register(_map);
    }

    public void Dispose() => _temp.Delete(true);

    [Fact]
    public async Task CopiesRemainPortableWithSourceAndDigestAfterMovingFolder()
    {
        byte[] track = "<gpx version='1.1'><trk/></gpx>"u8.ToArray();
        string original = Path.Combine(_temp.FullName, "private recording.gpx");
        await File.WriteAllBytesAsync(original, track);
        var map = new byte[ResourceLimits.BytesPerMiB + 1];
        new Random(42).NextBytes(map);
        string approved = Convert.ToHexString(SHA256.HashData(map));
        ProjectAsset gpx, raster;
        using (var files = new ProjectAssets(Root))
        {
            var store = new ManagedAssetStore(_project, files, _limits);
            await using var input = File.OpenRead(original);
            gpx = await store.CopyGpxAsync(input, _track.Id);
            Assert.True(input.CanRead);
            raster = await store.CopyApprovedMapAsync(new MemoryStream(map), _map.Id, approved.ToLowerInvariant());
        }

        Assert.Equal(track, await File.ReadAllBytesAsync(original));
        Assert.Equal(2, _project.Assets.Count);
        Assert.Equal(AssetKind.Gpx, gpx.Kind);
        Assert.Equal(AssetKind.Map, raster.Kind);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(track)), gpx.Sha256);
        Assert.Equal(approved, raster.Sha256);
        Assert.Equal(map.Length, raster.ByteCount);
        Assert.Equal(_map, _project.Sources.Find(raster.SourceId));
        Assert.Equal(_track, _project.Sources.Find(gpx.SourceId));
        Assert.Empty(_project.CommercialUse.Approvals);
        var json = JsonSerializer.Serialize(_project.Assets.Values);
        Assert.DoesNotContain("private recording", json);

        string moved = Path.Combine(_temp.FullName, "Moved");
        Directory.Move(Root, moved);
        var restored = new AdventureProject("Test", AdventureActivity.Hiking, "Loop", "North");
        foreach (var source in _project.Sources.Records)
            restored.Sources.Register(source);
        foreach (var record in JsonSerializer.Deserialize<ProjectAsset[]>(json)!)
            restored.RegisterAsset(record);
        using var reopened = new ProjectAssets(moved);
        var reader = new ManagedAssetStore(restored, reopened, _limits);
        foreach (var asset in restored.Assets.Values)
        {
            Assert.StartsWith("Assets/", asset.RelativePath);
            await using var stream = await reader.OpenVerifiedAsync(asset.Id);
            Assert.Equal(0, stream.Position);
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes);
            Assert.Equal(asset.Kind == AssetKind.Gpx ? track : map, bytes.ToArray());
        }
    }

    [Fact]
    public async Task ChangedCopyFailsEvenAtSameLengthAndOtherCopiesStayIntact()
    {
        using var files = new ProjectAssets(Root);
        var store = new ManagedAssetStore(_project, files, _limits);
        var first = await store.CopyGpxAsync(new MemoryStream([1, 2]), _track.Id);
        var second = await store.CopyGpxAsync(new MemoryStream([1, 2]), _track.Id);
        Assert.NotEqual(first.RelativePath, second.RelativePath);
        await File.WriteAllBytesAsync(Path.Combine(Root, first.RelativePath), [2, 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.OpenVerifiedAsync(first.Id));
        await using var unchanged = await store.OpenVerifiedAsync(second.Id);
        Assert.Equal(1, unchanged.ReadByte());
    }

    [Fact]
    public async Task InvalidInputsAndFailedApprovalLeaveNoManagedCopies()
    {
        using var files = new ProjectAssets(Root);
        var store = new ManagedAssetStore(_project, files, _limits);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CopyGpxAsync(new MemoryStream([1]), Guid.NewGuid()));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CopyApprovedMapAsync(new MemoryStream([1]), _map.Id, ""));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.CopyApprovedMapAsync(new MemoryStream([1]), _map.Id, new string('0', 64)));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.CopyGpxAsync(new MemoryStream(), _track.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.CopyGpxAsync(new MemoryStream(new byte[ResourceLimits.BytesPerMiB + 1]), _track.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.CopyApprovedMapAsync(new MemoryStream(new byte[2 * ResourceLimits.BytesPerMiB + 1]), _map.Id, new string('A', 64)));
        Assert.Empty(_project.Assets);
        Assert.Empty(Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void RestoredRecordsRequireSafePathsKnownProvenanceAndUniqueIds()
    {
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Gpx, _track.Id, "Assets/track.gpx",
            125, CommercialUseTests.Digest);
        Assert.Throws<IOException>(() => _project.RegisterAsset(asset with { RelativePath = "Assets/../escape.gpx" }));
        Assert.Throws<IOException>(() => _project.RegisterAsset(asset with { RelativePath = @"C:\private.gpx" }));
        Assert.Throws<ArgumentException>(() => _project.RegisterAsset(asset with { SourceId = Guid.NewGuid() }));
        Assert.Throws<ArgumentException>(() => _project.RegisterAsset(asset with { Sha256 = "bad" }));
        Assert.Empty(_project.Assets);
        _project.RegisterAsset(asset);
        Assert.Throws<ArgumentException>(() => _project.RegisterAsset(asset with { ByteCount = 3 }));
        Assert.Equal(asset, _project.Assets[asset.Id]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedCopyIsRemoved(bool cancel)
    {
        using var files = new ProjectAssets(Root);
        var store = new ManagedAssetStore(_project, files, _limits);
        using var stop = new CancellationTokenSource();
        using var input = new InterruptedInput(cancel ? stop : null);
        Task Copy() => store.CopyGpxAsync(input, _track.Id, stop.Token);
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Copy);
        else
            await Assert.ThrowsAsync<IOException>(Copy);
        Assert.True(input.CanRead);
        Assert.Empty(_project.Assets);
        Assert.Empty(Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories));
    }

    private sealed class InterruptedInput(CancellationTokenSource? stop) : MemoryStream(new byte[128 * 1024])
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0)
                return base.ReadAsync(buffer, cancellationToken);
            stop?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new IOException("Simulated read failure.");
        }
    }
}
