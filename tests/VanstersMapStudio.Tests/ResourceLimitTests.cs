using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ResourceLimitTests
{
    private const int MiB = (int)ResourceLimits.BytesPerMiB;

    [Theory]
    [InlineData(InputKind.Project, 16)]
    [InlineData(InputKind.Gpx, 64)]
    [InlineData(InputKind.Raster, 512)]
    public void FileLimitIsInclusive(InputKind kind, long expectedMiB)
    {
        var limits = new ResourceLimits(new());
        var bytes = expectedMiB * MiB;
        limits.CheckFile(kind, bytes);
        Assert.Throws<InvalidDataException>(() => limits.CheckFile(kind, bytes + 1));
        Assert.Throws<InvalidDataException>(() => limits.CheckFile(kind, -1));
    }

    [Fact]
    public async Task GrowingStreamCannotBypassInitialCheck()
    {
        var limits = new ResourceLimits(new AppSettings(GpxMiB: 1));
        using var source = new MemoryStream();
        source.SetLength(MiB);
        using var limited = new LimitedInputStream(source, InputKind.Gpx, limits);
        await limited.CopyToAsync(Stream.Null);
        Assert.Equal(-1, limited.ReadByte());
        source.SetLength(MiB + 1);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await limited.ReadExactlyAsync(new byte[1].AsMemory()));
        source.Position = 0;
        Assert.Throws<InvalidDataException>(() => new LimitedInputStream(source, InputKind.Gpx, limits));
    }

    [Fact]
    public void CompressedPngFitsFileBudgetButFailsBeforePixelDecode()
    {
        const int width = 1024, height = 512, bytesPerPixel = 4;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96,
            PixelFormats.Bgra32, null, new byte[width * height * bytesPerPixel], width * bytesPerPixel)));
        using var png = new MemoryStream();
        encoder.Save(png);
        png.Position = 0;

        var limits = new ResourceLimits(new AppSettings(RasterMiB: 1, DecodedImageMiB: 1));
        limits.CheckFile(InputKind.Raster, png.Length);
        var frame = BitmapFrame.Create(png, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        var error = Assert.Throws<InvalidDataException>(() =>
            limits.CheckRaster(frame.PixelWidth, frame.PixelHeight, bytesPerPixel));
        Assert.Contains("Decoded image", error.Message);
    }

    [Fact]
    public void GeometryPixelsAndStrideAreCheckedIndependently()
    {
        var limits = new ResourceLimits(new AppSettings(RasterWidth: 1024, RasterHeight: 512,
            RasterPixels: 262144, DecodedImageMiB: 1));
        Assert.Equal(MiB, limits.CheckRaster(1024, 256, 4));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1025, 1, 4));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1, 513, 4));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1024, 257, 1));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1024, 256, 4, 4097));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1024, 1, 4, 4095));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(1, 2, 4, long.MaxValue));
        Assert.Throws<InvalidDataException>(() => limits.CheckRaster(0, 1, 4));
    }

    [Fact]
    public void IncrementalLimitsCannotWrapOrAcceptNegativeCounts()
    {
        var limits = new ResourceLimits(new AppSettings(SampleCount: 10, CacheMiB: 1, DecodedImageMiB: 1));
        Assert.Equal(10, limits.AddSamples(8, 2));
        Assert.Throws<InvalidDataException>(() => limits.AddSamples(10, 1));
        Assert.Throws<InvalidDataException>(() => limits.AddSamples(1, -1));
        Assert.Equal(MiB, limits.AddCacheBytes(MiB - 1, 1));
        Assert.Throws<InvalidDataException>(() => limits.AddCacheBytes(MiB, 1));
        Assert.Throws<InvalidDataException>(() => limits.AddDecodedBytes(long.MaxValue, 1));
        Assert.Throws<InvalidDataException>(() => limits.AddDecodedBytes(MiB, 1));
    }

    [Fact]
    public void MemoryCheckAccountsForCombinedBudgets()
    {
        var limits = new ResourceLimits(new());
        Assert.NotNull(limits.CapacityWarning(1024L * MiB));
        Assert.Null(limits.CapacityWarning(4096L * MiB));
    }

    [Theory]
    [InlineData(nameof(AppSettings.ProjectMiB), 256)]
    [InlineData(nameof(AppSettings.GpxMiB), 1024)]
    [InlineData(nameof(AppSettings.SampleCount), 10000000)]
    [InlineData(nameof(AppSettings.RasterMiB), 16384)]
    [InlineData(nameof(AppSettings.RasterWidth), 65536)]
    [InlineData(nameof(AppSettings.RasterHeight), 65536)]
    [InlineData(nameof(AppSettings.RasterPixels), 1000000000)]
    [InlineData(nameof(AppSettings.DecodedImageMiB), 65536)]
    [InlineData(nameof(AppSettings.CacheMiB), 65536)]
    public void HardBoundsApplyToEachSetting(string name, int maximum)
    {
        var property = typeof(AppSettings).GetProperty(name)!;
        var settings = new AppSettings();
        property.SetValue(settings, maximum);
        Assert.Null(settings.Validate());
        property.SetValue(settings, maximum + 1);
        Assert.NotNull(settings.Validate());
        property.SetValue(settings, 0);
        Assert.NotNull(settings.Validate());
    }
}
