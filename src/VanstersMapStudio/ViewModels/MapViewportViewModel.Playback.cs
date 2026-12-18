using System;
using System.Threading.Tasks;

namespace VanstersMapStudio.ViewModels;

public sealed partial class MapViewportViewModel
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long _startedAt;
    private int _startFrame;

    public bool IsPlaying { get; private set => SetProperty(ref field, value); }

    public void Play()
    {
        if (IsPlaying || !ShowIntroCamera || _scene == null || Size == default ||
            _lifetime.IsCancellationRequested) return;
        MovePlayhead(IntroFrame == LastIntroFrame ? 0 : IntroFrame);
        _startFrame = IntroFrame;
        _startedAt = _clock.GetTimestamp();
        IsPlaying = true;
    }

    public void Pause() => IsPlaying = false;

    public void Stop() => IntroFrame = 0;
    public void StepBack() => IntroFrame--;
    public void StepForward() => IntroFrame++;

    // Called on the UI thread at display refresh. Never invalidate a slow render
    // just because a later frame is due, or no frame may ever reach the screen.
    public Task AdvancePlaybackAsync()
    {
        if (!IsPlaying || _checkingLabels || !_rendering.IsCompleted) return _rendering;
        var elapsed = _clock.GetElapsedTime(_startedAt);
        var timing = _output.Timing;
        decimal frames = (decimal)elapsed.Ticks * timing.RateNumerator /
            (TimeSpan.TicksPerSecond * (decimal)timing.RateDenominator);
        decimal due = _startFrame + decimal.Floor(frames);
        if (due >= timing.FrameCount) Pause();
        int index = (int)Math.Min(due, LastIntroFrame);
        if (index != IntroFrame) MovePlayhead(index);
        return _rendering;
    }
}
