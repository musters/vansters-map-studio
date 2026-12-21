using System;
using System.Threading.Tasks;

namespace VanstersMapStudio.ViewModels;

public sealed partial class MapViewportViewModel
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long _startedAt;
    private int _startFrame;

    public bool IsPlaying { get; private set => SetProperty(ref field, value); }

    internal Func<bool>? HasPendingOutput { get; init; }
    public string TravelSecondsText { get; set => SetProperty(ref field, value); } =
        project.Output.Schedule is { Starts: var starts }
            ? PhaseEditorViewModel.Format(starts.HoldSeconds - starts.TravelSeconds) : "";
    public string SpeedSummary { get; private set => SetProperty(ref field, value); } = DescribeSpeed(project.Output);
    public string? SpeedError { get; private set => SetProperty(ref field, value); }

    private static string DescribeSpeed(Core.ProjectOutput output)
    {
        if (output.Schedule is not { } schedule) return "Increase the intro to at least four frames.";
        var timing = output.Timing;
        decimal travel = timing.FrameStartSeconds(schedule.HoldFrame) - timing.FrameStartSeconds(schedule.TravelFrame);
        return $"Travel {travel:0.###} s · Intro {timing.ActualSeconds:0.###} s";
    }

    public Task ApplySpeedAsync()
    {
        if (readOnly || !CanEditStroke || _lifetime.IsCancellationRequested || !HasIntroCamera)
            return Task.CompletedTask;
        if (!ReferenceEquals(project.Output, _output) || HasPendingOutput?.Invoke() == true)
        {
            SpeedError = "Close the map and apply your duration and preset edits first.";
            return Task.CompletedTask;
        }

        decimal seconds;
        try
        {
            seconds = PhaseEditorViewModel.ParseSeconds(TravelSecondsText, "marker travel");
            project.SetMarkerTravelSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            SpeedError = "Choose a travel duration that fits the supported frame range.";
            return Task.CompletedTask;
        }
        catch (ArgumentException error)
        {
            SpeedError = error.Message;
            return Task.CompletedTask;
        }

        Pause();
        SpeedError = null;
        TravelSecondsText = PhaseEditorViewModel.Format(seconds);
        _output = project.Output;
        SpeedSummary = DescribeSpeed(_output);
        LastIntroFrame = _output.Timing.LastFrameIndex;
        int start = _output.Schedule!.TravelFrame;
        if (ShowIntroCamera && IntroFrame == start) return PreviewCameraAsync();
        IntroFrame = start;
        ShowIntroCamera = true;
        return _rendering;
    }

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
