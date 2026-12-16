using System;
using System.IO;

namespace VanstersMapStudio.Core;

public sealed class ResourceCapacityException(string message) : IOException(message);

public enum InputKind { Project, Gpx, Raster }

public sealed class ResourceLimits
{
    public const long BytesPerMiB = 1024L * 1024;
    private const int MemoryHeadroomFactor = 2;
    private const int EstimatedBytesPerSample = 128;
    private const int ProjectExpansionFactor = 4;
    private readonly AppSettings _settings;

    public ResourceLimits(AppSettings settings)
    {
        if (settings.Validate() is string error)
            throw new ArgumentException(error, nameof(settings));
        _settings = settings;
    }

    public string? CapacityWarning(long availableBytes)
    {
        // Estimate simultaneous image, cache, route and parsed project storage.
        long workingBytes = checked((_settings.DecodedImageMiB + _settings.CacheMiB +
            ProjectExpansionFactor * _settings.ProjectMiB) * BytesPerMiB +
            (long)_settings.SampleCount * EstimatedBytesPerSample);
        if (workingBytes <= availableBytes / MemoryHeadroomFactor)
            return null;

        return $"Estimated working memory ({(workingBytes + BytesPerMiB - 1) / BytesPerMiB:N0} MiB) exceeds " +
            "half the application memory limit. Reduce image, cache, sample or project limits.";
    }

    public long FileBytes(InputKind kind) => BytesPerMiB * (kind switch
    {
        InputKind.Project => _settings.ProjectMiB,
        InputKind.Gpx => _settings.GpxMiB,
        InputKind.Raster => _settings.RasterMiB,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    });

    public void CheckFile(InputKind kind, long bytes) =>
        CheckTotal(0, bytes, FileBytes(kind), $"{kind} file bytes");

    public long AddSamples(long current, long count) =>
        CheckTotal(current, count, _settings.SampleCount, "GPS samples");

    public long AddCacheBytes(long current, long bytes) =>
        CheckTotal(current, bytes, _settings.CacheMiB * BytesPerMiB, "Cache bytes");

    public long AddDecodedBytes(long current, long bytes) =>
        CheckTotal(current, bytes, _settings.DecodedImageMiB * BytesPerMiB, "Decoded image bytes");

    // Use the output format and actual row pitch, including padding, before allocating.
    public long CheckRaster(int width, int height, int bytesPerPixel, long? stride = null)
    {
        if (width <= 0 || height <= 0 || bytesPerPixel <= 0)
            throw new InvalidDataException("Invalid raster dimensions or pixel format. Check the source image.");
        CheckTotal(0, width, _settings.RasterWidth, "Raster width");
        CheckTotal(0, height, _settings.RasterHeight, "Raster height");
        CheckTotal(0, checked((long)width * height), _settings.RasterPixels, "Decoded pixels");
        var minimumStride = checked((long)width * bytesPerPixel);
        long pitch = stride ?? minimumStride;
        if (pitch < minimumStride || pitch > long.MaxValue / height)
            throw new InvalidDataException("Invalid raster row size. Check the image format or reduce its dimensions.");
        return AddDecodedBytes(0, checked(pitch * height));
    }

    private static long CheckTotal(long current, long delta, long limit, string resource)
    {
        if (current < 0 || delta < 0 || current > limit - delta)
            throw new InvalidDataException($"{resource} exceed the limit of {limit:N0}. Reduce the input or review Settings.");
        return checked(current + delta);
    }
}
