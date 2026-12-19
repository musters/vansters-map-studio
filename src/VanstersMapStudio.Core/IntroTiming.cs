using System;

namespace VanstersMapStudio.Core;

public sealed class IntroTiming
{
    public const decimal DefaultSeconds = 15m;
    public const int DefaultFramesPerSecond = 30;
    public const int FractionDigits = 3;
    public static IntroTiming Default { get; } = new(DefaultSeconds);

    public decimal Seconds { get; }
    public int RateNumerator { get; }
    public int RateDenominator { get; }
    public int FrameCount { get; }
    public int LastFrameIndex => FrameCount - 1;
    public decimal ActualSeconds => (decimal)FrameCount * RateDenominator / RateNumerator;

    public decimal FrameStartSeconds(int index)
    {
        if (index < 0 || index >= FrameCount) throw new ArgumentOutOfRangeException(nameof(index));
        return (decimal)index * RateDenominator / RateNumerator;
    }

    public IntroTiming(decimal seconds, int rateNumerator = DefaultFramesPerSecond, int rateDenominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rateNumerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rateDenominator);
        if (seconds <= 0 || decimal.Round(seconds, FractionDigits) != seconds)
            throw new ArgumentOutOfRangeException(nameof(seconds), "Enter positive seconds with up to three decimal places.");

        // Bound the product before multiplying. Round once to the nearest frame,
        // with half frames rounding up, even for rates such as 30000/1001.
        decimal limit = (int.MaxValue + 0.5m) * rateDenominator;
        if (seconds > limit)
            throw new ArgumentOutOfRangeException(nameof(seconds), "The intro exceeds the frame index range.");
        decimal count = RoundFrames(seconds, rateNumerator, rateDenominator);
        if (count < 1 || count > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(seconds), "The duration must yield at least one frame and fit the frame index range.");

        Seconds = seconds;
        RateNumerator = rateNumerator;
        RateDenominator = rateDenominator;
        FrameCount = (int)count;
    }

    internal int FrameBoundary(decimal seconds) => (int)RoundFrames(seconds, RateNumerator, RateDenominator);

    internal long AnimationFrames(int milliseconds)
    {
        if (milliseconds == 0) return 0;
        const decimal millisecondsPerSecond = 1000m;
        return Math.Max(1L, (long)RoundFrames(milliseconds / millisecondsPerSecond, RateNumerator, RateDenominator));
    }

    private static decimal RoundFrames(decimal seconds, int numerator, int denominator) =>
        decimal.Round(seconds * numerator / denominator, 0, MidpointRounding.AwayFromZero);
}
