using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public sealed record AppSettings(
    string FFmpegPath = "",
    string FFprobePath = "",
    int DecodedImageMiB = 512,
    int CacheMiB = 256,
    int ProjectMiB = 16,
    int GpxMiB = 64,
    int SampleCount = 500_000,
    int RasterMiB = 512,
    int RasterWidth = 16_384,
    int RasterHeight = 16_384,
    int RasterPixels = 100_000_000)
{
    public const int MaxProjectMiB = 256;
    public const int MaxGpxMiB = 1_024;
    public const int MaxSampleCount = 10_000_000;
    public const int MaxRasterMiB = 16_384;
    public const int MaxRasterWidth = 65_536;
    public const int MaxRasterHeight = 65_536;
    public const int MaxRasterPixels = 1_000_000_000;
    public const int MaxDecodedImageMiB = 65_536;
    public const int MaxCacheMiB = 65_536;

    public bool RaisesLimitsFrom(AppSettings previous) =>
        ProjectMiB > previous.ProjectMiB ||
        GpxMiB > previous.GpxMiB ||
        SampleCount > previous.SampleCount ||
        RasterMiB > previous.RasterMiB ||
        RasterWidth > previous.RasterWidth ||
        RasterHeight > previous.RasterHeight ||
        RasterPixels > previous.RasterPixels ||
        DecodedImageMiB > previous.DecodedImageMiB ||
        CacheMiB > previous.CacheMiB;

    public string? Validate()
    {
        if (!IsToolPath(FFmpegPath) || !IsToolPath(FFprobePath))
            return "Use full local .exe paths or leave the tool fields blank.";
        if (ProjectMiB is < 1 or > MaxProjectMiB)
            return $"Project file (MiB) must be between 1 and {MaxProjectMiB:N0}.";
        if (GpxMiB is < 1 or > MaxGpxMiB)
            return $"GPX file (MiB) must be between 1 and {MaxGpxMiB:N0}.";
        if (SampleCount is < 1 or > MaxSampleCount)
            return $"GPS samples must be between 1 and {MaxSampleCount:N0}.";
        if (RasterMiB is < 1 or > MaxRasterMiB)
            return $"Raster file (MiB) must be between 1 and {MaxRasterMiB:N0}.";
        if (RasterWidth is < 1 or > MaxRasterWidth)
            return $"Raster width (px) must be between 1 and {MaxRasterWidth:N0}.";
        if (RasterHeight is < 1 or > MaxRasterHeight)
            return $"Raster height (px) must be between 1 and {MaxRasterHeight:N0}.";
        if (RasterPixels is < 1 or > MaxRasterPixels)
            return $"Decoded pixels must be between 1 and {MaxRasterPixels:N0}.";
        if (DecodedImageMiB is < 1 or > MaxDecodedImageMiB)
            return $"Decoded image (MiB) must be between 1 and {MaxDecodedImageMiB:N0}.";
        if (CacheMiB is < 1 or > MaxCacheMiB)
            return $"Cache (MiB) must be between 1 and {MaxCacheMiB:N0}.";
        return null;
    }

    private static bool IsToolPath(string? path) => path == "" ||
        (path != null && Path.IsPathFullyQualified(path)
            && path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':'
            && path.AsSpan(2).IndexOfAny("<>:\"|?*") < 0 && !Array.Exists(path.ToCharArray(), char.IsControl)
            && Path.GetFileName(path).Length > 4 && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
}

public sealed class SettingsConflictException : IOException
{
    public SettingsConflictException() : base("Settings changed since loading.") { }
}

public interface ISettingsStore
{
    AppSettings Current { get; }
    string? Warning { get; }
    bool CanSave { get; }
    Task LoadAsync(CancellationToken token = default);
    Task SaveAsync(AppSettings proposed, CancellationToken token = default);
}
