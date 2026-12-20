using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class ExportProgressTests
{
    private sealed class Clock : TimeProvider
    {
        private long _seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Interlocked.Read(ref _seconds);
        public void Advance(int seconds) => Interlocked.Add(ref _seconds, seconds);
    }

    private static Task<bool> Run(ExportProgress progress, Func<ExportSnapshot, CancellationToken, Task> consume,
        OutputKind kind = OutputKind.PngSequence, CancellationToken token = default)
    {
        var project = new AdventureProject("Loop", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        project.SetOutput(0.2m, ExportPreset.Default);
        return ExportSnapshot.RunAsync(project, Path.GetTempPath(), new ResourceLimits(new()), null,
            _ => throw new InvalidOperationException(), consume, token, kind, confirmLarge: _ => true, progress: progress);
    }

    [Fact]
    public async Task FramesAndElapsedNeverRegressAndFinalWriteIsNotSuccess()
    {
        var clock = new Clock();
        var progress = new ExportProgress(clock);
        Assert.Equal(ExportStage.Waiting, progress.Read().Stage);
        Assert.True(await Run(progress, (job, _) =>
        {
            Assert.Null(progress.Read().Remaining);
            var buffer = new byte[job.Size.ByteCount];
            for (int i = 0; i < 6; i++)
            {
                clock.Advance(2);
                job.RenderPng(i, buffer);
                var reading = progress.Read();
                Assert.Equal(i + 1, reading.Rendered);
                Assert.Equal(6, reading.Total);
                Assert.Equal(TimeSpan.FromSeconds(2 * (i + 1)), reading.Elapsed);
                if (i < 5) Assert.Equal(TimeSpan.FromSeconds(2 * (5 - i)), reading.Remaining);
                if (i == 1)
                {
                    job.RenderPng(0, buffer);
                    Assert.Equal(reading, progress.Read());
                }
            }
            Assert.Equal(ExportStage.Finishing, progress.Read().Stage);
            Assert.Null(progress.Read().Remaining);
            clock.Advance(4);
            return Task.CompletedTask;
        }));
        clock.Advance(10);
        Assert.Equal(new ExportReading(ExportStage.Finished, 6, 6, TimeSpan.FromSeconds(16), TimeSpan.Zero), progress.Read());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(progress, (_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task FailedStillAndCanceledJobNeverReportSuccess()
    {
        var progress = new ExportProgress();
        await Assert.ThrowsAsync<IOException>(() => Run(progress, (job, _) =>
        {
            job.RenderPng(3, new byte[job.Size.ByteCount]);
            Assert.Equal(ExportStage.Finishing, progress.Read().Stage);
            throw new IOException("Write failed");
        }, OutputKind.IntroPng));
        Assert.Equal(1, progress.Read().Rendered);
        Assert.Equal(ExportStage.Failed, progress.Read().Stage);
        Assert.Null(progress.Read().Remaining);
        var canceled = new ExportProgress();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(canceled, (_, _) => Task.CompletedTask,
            token: new CancellationToken(true)));
        Assert.Equal(ExportStage.Canceled, canceled.Read().Stage);
        Assert.Equal(0, canceled.Read().Rendered);
    }

    [Fact]
    public async Task IncompleteConsumerStopsAndFreezesWithoutAnEstimate()
    {
        var clock = new Clock();
        var progress = new ExportProgress(clock);
        await Run(progress, (job, _) =>
        {
            clock.Advance(25 * 3600 + 61);
            job.RenderPng(0, new byte[job.Size.ByteCount]);
            var model = new ExportProgressViewModel(progress.Read());
            Assert.Equal("Elapsed 25:01:01", model.Elapsed);
            Assert.Equal("Estimated remaining 125:05:05", model.Remaining);
            return Task.CompletedTask;
        });
        var reading = progress.Read();
        Assert.Equal(ExportStage.Stopped, reading.Stage);
        Assert.Null(reading.Remaining);
        clock.Advance(60);
        Assert.Equal(reading, progress.Read());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DispatcherProcessesInputWhilePngWriterIsBlocked(bool cancel)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await ExerciseView(cancel); }
                catch (Exception error) { failure = error; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.Null(failure);
    }

    private static async Task ExerciseView(bool cancel)
    {
        var clock = new Clock();
        var progress = new ExportProgress(clock);
        var view = new ExportProgressView(progress);
        var displayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.DataContextChanged += (_, args) =>
        {
            if (args.NewValue is ExportProgressViewModel { Reading.Rendered: 2 }) displayed.TrySetResult();
            if (args.NewValue is ExportProgressViewModel { Reading.Ended: true }) finished.TrySetResult();
        };
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        await Dispatcher.Yield(DispatcherPriority.Input);
        string Label(string name) => ((TextBlock)view.FindName(name)).Text;
        Assert.Equal("Estimated remaining —", Label("RemainingText"));
        var button = (Button)view.FindName("CancelButton");
        Assert.False(button.IsEnabled);
        var job = Run(progress, (snapshot, _) =>
        {
            clock.Advance(4);
            return snapshot.StreamPngSequenceAsync(async (_, _, token) =>
            {
                try { await release.Task.WaitAsync(token); }
                finally
                {
                    closing.TrySetResult();
                    await release.Task;
                }
            });
        });
        try
        {
            await displayed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await view.Dispatcher.InvokeAsync(() =>
            {
                Assert.False(job.IsCompleted);
                Assert.Equal("Rendering", Label("StageText"));
                Assert.Equal("2 of 6 frames rendered", Label("FrameText"));
                Assert.Equal("Elapsed 00:00:04", Label("ElapsedText"));
                Assert.Equal("Estimated remaining 00:00:08", Label("RemainingText"));
                Assert.Equal(2, ((ProgressBar)view.FindName("Frames")).Value);
                Assert.True(button.IsEnabled);
                if (cancel) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, DispatcherPriority.Input);
            if (cancel)
            {
                await closing.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Dispatcher.Yield(DispatcherPriority.Input);
                Assert.False(button.IsEnabled);
                Assert.Equal("Canceling…", button.Content);
                Assert.True(progress.Read().IsBusy);
                Assert.False(job.IsCompleted);
            }
        }
        finally { release.TrySetResult(); }
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
        else Assert.True(await job);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(progress.Read().IsBusy);
        await Dispatcher.Yield(DispatcherPriority.Input);
        Assert.False(button.IsEnabled);
        Assert.Equal(cancel ? "Canceled" : "Finished", Label("StageText"));
        Assert.Equal(cancel ? "Estimated remaining —" : "Estimated remaining 00:00:00", Label("RemainingText"));
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }
}
