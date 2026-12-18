using System;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class PlaybackTests
{
    internal sealed class PreviewClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan duration) => _ticks += duration.Ticks;
    }

    private readonly PreviewClock _clock = new();
    private readonly AdventureProject _trip = new("Trip", AdventureActivity.Hiking, "Lake", "Ontario")
    {
        RouteSegments = [[new(-75.001, 46), new(-75, 46.001), new(-74.999, 46)]]
    };

    private async Task<MapViewportViewModel> OpenAsync(IFrameRenderer renderer)
    {
        var view = new MapViewportViewModel(_trip, renderer, readOnly: true, clock: _clock);
        await view.ResizeAsync(new(320, 180));
        view.ShowIntroCamera = true;
        await view.LoadAsync();
        return view;
    }

    [Theory]
    [InlineData(24, 1, 1000, 24)]
    [InlineData(60, 1, 250, 15)]
    [InlineData(30000, 1001, 1001, 30)]
    [InlineData(60000, 1001, 1001, 60)]
    public async Task PlaybackUsesExactBoundariesAndResumesAtThePausedIndex(int numerator,
        int denominator, int milliseconds, int expected)
    {
        _trip.SetOutput(15, new ExportPreset(IntroResolution.HD, numerator, denominator, 960, 720,
            ExportPreset.Default.Control));
        using var view = await OpenAsync(new Direct2DFrameRenderer());
        view.Play();
        _clock.Advance(TimeSpan.FromMilliseconds(milliseconds) - TimeSpan.FromTicks(1));
        await view.AdvancePlaybackAsync();
        Assert.Equal(expected - 1, view.IntroFrame);
        _clock.Advance(TimeSpan.FromTicks(1));
        await view.AdvancePlaybackAsync();
        Assert.Equal(expected, view.IntroFrame);
        view.Pause();
        _clock.Advance(TimeSpan.FromHours(1));
        await view.AdvancePlaybackAsync();
        Assert.Equal(expected, view.IntroFrame);
        view.Play();
        _clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
        await view.AdvancePlaybackAsync();
        Assert.Equal(2 * expected, view.IntroFrame);
        view.StepBack();
        Assert.False(view.IsPlaying);
        Assert.Equal(2 * expected - 1, view.IntroFrame);
        view.Stop();
        view.StepBack();
        Assert.Equal(0, view.IntroFrame);
    }

    [Fact]
    public async Task EndHoldsTheFinalFrameAndReplayRestartsWhileNavigationAndDisposalPause()
    {
        using var view = await OpenAsync(new Direct2DFrameRenderer());
        view.Play();
        _clock.Advance(TimeSpan.FromSeconds(15) - TimeSpan.FromTicks(1));
        await view.AdvancePlaybackAsync();
        Assert.True(view.IsPlaying);
        Assert.Equal(449, view.IntroFrame);
        _clock.Advance(TimeSpan.FromTicks(1));
        await view.AdvancePlaybackAsync();
        Assert.False(view.IsPlaying);
        view.StepForward();
        Assert.Equal(449, view.IntroFrame);
        view.Play();
        Assert.Equal(0, view.IntroFrame);
        view.SeekText = "85";
        Assert.False(view.IsPlaying);
        await view.SeekAsync();
        Assert.Equal(85, view.IntroFrame);
        view.Play();
        view.IntroFrame = 77;
        Assert.False(view.IsPlaying);
        view.Play();
        view.Stop();
        Assert.False(view.IsPlaying);
        Assert.Equal(0, view.IntroFrame);
        view.Play();
        view.Dispose();
        Assert.False(view.IsPlaying);
        await view.AdvancePlaybackAsync();
        Assert.Null(view.Image);
    }

    private sealed class SlowRenderer : IFrameRenderer, IDisposable
    {
        public readonly ManualResetEventSlim Resume = new();
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            new Direct2DFrameRenderer().Measure(text, font, token);

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default)
        {
            if (state.FrameIndex == 3)
            {
                Started.SetResult();
                if (!Resume.Wait(TimeSpan.FromSeconds(5), cancellationToken)) throw new TimeoutException();
            }
            destination.Fill((byte)state.FrameIndex);
            return new([]);
        }

        public void Dispose() => Resume.Dispose();
    }

    [Fact]
    public async Task SlowRenderPublishesBeforeCatchingUpWithoutQueuingInterveningFrames()
    {
        using var renderer = new SlowRenderer();
        using var view = await OpenAsync(renderer);
        view.Play();
        _clock.Advance(TimeSpan.FromMilliseconds(100));
        var busy = view.AdvancePlaybackAsync();
        await renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Same(busy, view.AdvancePlaybackAsync());
        Assert.Equal(3, view.IntroFrame);
        renderer.Resume.Set();
        await busy;
        var pixels = new byte[view.Size.ByteCount];
        view.Image!.CopyPixels(pixels, view.Size.Stride, 0);
        Assert.Equal(3, pixels[0]);
        await view.AdvancePlaybackAsync();
        Assert.Equal(63, view.IntroFrame);
        _clock.Advance(TimeSpan.FromDays(1));
        await view.AdvancePlaybackAsync();
        Assert.False(view.IsPlaying);
        Assert.Equal(449, view.IntroFrame);
    }
}
