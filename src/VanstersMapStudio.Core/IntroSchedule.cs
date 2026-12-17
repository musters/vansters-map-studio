using System;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

public enum IntroPhase { Establish, Approach, Travel, FinalHold }

// Adjacent phases share one boundary. The first and last edges belong to IntroTiming.
public sealed record PhaseStarts(decimal ApproachSeconds, decimal TravelSeconds, decimal HoldSeconds)
{
    public static PhaseStarts Automatic(decimal duration)
    {
        decimal Scale(int seconds) => decimal.Round(duration * seconds / IntroTiming.DefaultSeconds,
            IntroTiming.FractionDigits, MidpointRounding.AwayFromZero);
        return new(Scale(2), Scale(4), Scale(13));
    }
}

public readonly record struct PhasePosition(IntroPhase Phase, int StartFrame, int EndExclusive, int FrameIndex)
{
    public double Fraction => (double)(FrameIndex - StartFrame) / (EndExclusive - StartFrame);
}

public sealed class IntroSchedule
{
    private const int PhaseCount = 4;
    private const double EstablishScale = 2;
    public PhaseStarts Starts { get; }
    public int ApproachFrame { get; }
    public int TravelFrame { get; }
    public int HoldFrame { get; }
    public int FrameCount { get; }

    // A short single-frame output remains valid, but cannot preview four phases.
    internal static IntroSchedule? Create(IntroTiming timing, PhaseStarts? custom)
    {
        if (timing.FrameCount >= PhaseCount) return new(timing, custom);
        if (custom != null) throw new ArgumentException("Custom phases need at least four frames.");
        return null;
    }

    private IntroSchedule(IntroTiming timing, PhaseStarts? custom)
    {
        Starts = custom ?? PhaseStarts.Automatic(timing.Seconds);
        FrameCount = timing.FrameCount;
        if (custom != null)
        {
            if (Starts.ApproachSeconds <= 0 || Starts.ApproachSeconds >= Starts.TravelSeconds ||
                Starts.TravelSeconds >= Starts.HoldSeconds || Starts.HoldSeconds >= timing.Seconds)
                throw new ArgumentException("Phase starts must increase after zero and before the end of the intro.");
            CheckPrecision(Starts.ApproachSeconds);
            CheckPrecision(Starts.TravelSeconds);
            CheckPrecision(Starts.HoldSeconds);
        }

        ApproachFrame = timing.FrameBoundary(Starts.ApproachSeconds);
        TravelFrame = timing.FrameBoundary(Starts.TravelSeconds);
        HoldFrame = timing.FrameBoundary(Starts.HoldSeconds);
        if (custom == null)
        {
            // Reserve at least one frame per phase even at very low rates.
            ApproachFrame = Math.Clamp(ApproachFrame, 1, FrameCount - 3);
            TravelFrame = Math.Clamp(TravelFrame, ApproachFrame + 1, FrameCount - 2);
            HoldFrame = Math.Clamp(HoldFrame, TravelFrame + 1, FrameCount - 1);
        }
        else if (ApproachFrame <= 0 || TravelFrame <= ApproachFrame ||
            HoldFrame <= TravelFrame || HoldFrame >= FrameCount)
            throw new ArgumentException("Give each phase at least one frame at the selected rate.");
    }

    private static void CheckPrecision(decimal seconds)
    {
        if (decimal.Round(seconds, IntroTiming.FractionDigits) != seconds)
            throw new ArgumentException("Use at most three decimal places for phase starts.");
    }

    public PhasePosition AtFrame(int index)
    {
        if (index < 0 || index >= FrameCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (index < ApproachFrame) return new(IntroPhase.Establish, 0, ApproachFrame, index);
        if (index < TravelFrame) return new(IntroPhase.Approach, ApproachFrame, TravelFrame, index);
        if (index < HoldFrame) return new(IntroPhase.Travel, TravelFrame, HoldFrame, index);
        return new(IntroPhase.FinalHold, HoldFrame, FrameCount, index);
    }

    public FrameCamera CameraAt(int index, RouteBounds bounds, FrameSize size)
    {
        var position = AtFrame(index);
        var fit = bounds.Fit(size);
        if (position.Phase is IntroPhase.Travel or IntroPhase.FinalHold) return fit;
        double t = position.Phase == IntroPhase.Establish ? 0 : position.Fraction;
        // Smoothstep stops at both endpoints. Keep the projected route center fixed.
        double eased = t * t * (3 - 2 * t);
        double scale = EstablishScale + (1 - EstablishScale) * eased;
        return fit with { MetresPerPixel = fit.MetresPerPixel * scale };
    }
}
