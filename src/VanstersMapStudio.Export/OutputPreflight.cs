using System;
using System.Collections.Immutable;
using System.IO;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Export;

public enum OutputKind { Video, PngSequence, IntroPng, MinimapPng }
public readonly record struct OutputCapacity(long? AvailableMemory, long? AvailableDisk);

// Use the same packed BGRA row pitch and rounded schedule as the frame producer.
// Disk figures are planning estimates. Neither PNG compression nor CRF has a fixed ratio.
public sealed class OutputPreflight
{
    public const int RenderSurfaces = 3;
    public const int WorkingWarningMiB = 256;
    public const int DiskWarningMiB = 1024;
    public const int LongJobFrames = 1800;
    private const decimal BytesPerMB = 1_000_000m;
    private const decimal DiskShare = 0.8m;
    private const decimal MemoryShare = 0.5m;

    public OutputKind Kind { get; }
    public FrameSize Size { get; }
    public IntroTiming? Timing { get; }
    public int FrameCount => Timing?.FrameCount ?? 1;
    public int Buffers { get; }
    public long FrameBytes { get; }
    public long WorkingBytes { get; }
    public long? PngPlanningBytes { get; }
    public decimal? VideoMB { get; }
    public OutputCapacity Capacity { get; }
    public ImmutableArray<string> Warnings { get; }

    public OutputPreflight(ProjectOutput output, OutputKind kind, FrameSize size, ResourceLimits limits,
        OutputCapacity capacity, int? buffers = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (buffers is <= 0) throw new ArgumentOutOfRangeException(nameof(buffers));
        if (kind != OutputKind.MinimapPng && size != output.Preset.IntroSize)
            throw new InvalidDataException("Choose the applied intro resolution.");
        if (kind != OutputKind.MinimapPng && output.Schedule == null)
            throw new InvalidDataException("Increase the intro duration to at least four frames.");
        Kind = kind;
        Size = size;
        Capacity = capacity;
        Timing = kind is OutputKind.Video or OutputKind.PngSequence ? output.Timing : null;
        Buffers = buffers ?? (Timing == null ? 1 : FrameStream.BufferCount);
        FrameBytes = limits.CheckRaster(size.Width, size.Height, FrameSize.BytesPerPixel,
            (long)size.Width * FrameSize.BytesPerPixel);
        if (FrameBytes > Array.MaxLength)
            throw new InvalidDataException("Reduce the output dimensions to fit one BGRA buffer.");
        // One WIC target, a layer for opacity and either a label or panel layer.
        WorkingBytes = checked(FrameBytes * (Buffers + (long)RenderSurfaces));
        if (kind == OutputKind.Video)
        {
            if (output.Preset.Control.Mode == RateMode.Bitrate)
                VideoMB = output.Preset.Control.Value * output.Timing.ActualSeconds / 8m;
        }
        else PngPlanningBytes = checked(FrameBytes * FrameCount);

        var warnings = ImmutableArray.CreateBuilder<string>();
        if (WorkingBytes >= WorkingWarningMiB * ResourceLimits.BytesPerMiB)
            warnings.Add("Large frame buffers. Consider a smaller size.");
        if (capacity.AvailableMemory is long memory && WorkingBytes >= memory * MemoryShare)
            warnings.Add("Frame buffers could use at least half the available physical memory.");
        if (Timing?.FrameCount >= LongJobFrames)
            warnings.Add("Long render. Check the frame count and duration.");
        decimal? diskMB = VideoMB ?? PngPlanningBytes / BytesPerMB;
        if (diskMB >= DiskWarningMiB * ResourceLimits.BytesPerMiB / BytesPerMB)
            warnings.Add("Large output. Check free space before continuing.");
        if (capacity.AvailableDisk is long disk)
        {
            if (diskMB >= disk * DiskShare / BytesPerMB)
                warnings.Add("The estimate reaches at least 80% of free space. Consider another folder.");
            else if (diskMB == null && disk < DiskWarningMiB * ResourceLimits.BytesPerMiB)
                warnings.Add("Less than 1 GiB is free and the video size is uncertain.");
        }
        Warnings = warnings.ToImmutable();
    }
}
