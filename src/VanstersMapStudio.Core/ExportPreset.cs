using System;
using System.Text.Json.Serialization;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

[JsonConverter(typeof(JsonStringEnumConverter<IntroResolution>))]
public enum IntroResolution { HD, UHD }

[JsonConverter(typeof(JsonStringEnumConverter<RateMode>))]
public enum RateMode { Quality, Bitrate }

public sealed record VideoRateControl
{
    public const int DefaultQuality = 23;
    public const int MaximumQualityFactor = 51;
    public const int MaximumMbps = int.MaxValue / 1000; // libx264 uses integer kilobits per second.
    public RateMode Mode { get; }
    public int Value { get; }

    public VideoRateControl(RateMode mode, int value)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentException("Choose quality or target bitrate.");
        if (mode == RateMode.Quality && value is < 0 or > MaximumQualityFactor)
            throw new ArgumentException($"Enter a quality factor from 0 to {MaximumQualityFactor}.");
        if (mode == RateMode.Bitrate && value is < 1 or > MaximumMbps)
            throw new ArgumentException($"Enter a target bitrate from 1 to {MaximumMbps} Mb/s.");
        Mode = mode;
        Value = value;
    }
}

public sealed record ExportPreset
{
    public static ExportPreset Default { get; } = new(IntroResolution.HD, IntroTiming.DefaultFramesPerSecond,
        1, 960, 720, new(RateMode.Quality, VideoRateControl.DefaultQuality));

    public IntroResolution Resolution { get; }
    public int RateNumerator { get; }
    public int RateDenominator { get; }
    public int MinimapWidth { get; }
    public int MinimapHeight { get; }
    public VideoRateControl Control { get; }

    [JsonIgnore] public FrameSize IntroSize => Resolution == IntroResolution.HD ? new(1920, 1080) : new(3840, 2160);
    [JsonIgnore] public FrameSize MinimapSize => new(MinimapWidth, MinimapHeight);

    public ExportPreset(IntroResolution resolution, int rateNumerator, int rateDenominator,
        int minimapWidth, int minimapHeight, VideoRateControl control)
    {
        if (!Enum.IsDefined(resolution)) throw new ArgumentException("Choose an HD or UHD intro.");
        if (rateNumerator <= 0 || rateDenominator <= 0)
            throw new ArgumentException("Use a positive frame rate, for example 30 or 30000/1001.");
        if (minimapWidth <= 0 || minimapHeight <= 0 ||
            (long)minimapWidth * minimapHeight > Array.MaxLength / FrameSize.BytesPerPixel)
            throw new ArgumentException("Use positive minimap dimensions that fit in one BGRA frame buffer.");
        ArgumentNullException.ThrowIfNull(control);
        Resolution = resolution;
        RateNumerator = rateNumerator;
        RateDenominator = rateDenominator;
        MinimapWidth = minimapWidth;
        MinimapHeight = minimapHeight;
        Control = control;
    }
}

// Capture size, rate and rounded timing together for every consumer of a job.
public sealed class ProjectOutput
{
    public ExportPreset Preset { get; }
    public IntroTiming Timing { get; }
    public PhaseStarts? CustomPhases { get; }
    public TravelEasing Easing { get; }
    public IntroSchedule? Schedule { get; }
    public VideoSpec Video => new(Preset.IntroSize, Timing.FrameCount, Timing.RateNumerator, Timing.RateDenominator)
        { Control = Preset.Control };

    public ProjectOutput(decimal seconds, ExportPreset preset, PhaseStarts? customPhases = null,
        TravelEasing easing = TravelEasing.Linear)
    {
        ArgumentNullException.ThrowIfNull(preset);
        Timing = new IntroTiming(seconds, preset.RateNumerator, preset.RateDenominator);
        Schedule = IntroSchedule.Create(Timing, customPhases, easing);
        Easing = easing;
        CustomPhases = customPhases;
        Preset = preset;
    }
}
