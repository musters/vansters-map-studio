using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ExportCancellationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Cancel export ");
    private readonly ExportProgress _progress = new();
    private string Original => Path.Combine(_folder.FullName, "trip.mp4");
    private static readonly TimeSpan TimeoutLimit = TimeSpan.FromSeconds(15);

    public void Dispose() => _folder.Delete(true);

    private Task<bool> Run(OutputKind kind, Func<ExportSnapshot, string, CancellationToken, Task> use)
    {
        File.WriteAllText(Original, "completed");
        var project = new AdventureProject("Loop", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        project.SetOutput(0.2m, ExportPreset.Default);
        return ExportSnapshot.RunAsync(project, _folder.FullName, new ResourceLimits(new()), null,
            _ => throw new InvalidOperationException(), (job, _) =>
                job.WithTemporaryOutputAsync(_folder.FullName, (path, token) => use(job, path, token)),
            kind: kind, confirmLarge: _ => true, progress: _progress);
    }

    private async Task CheckCanceled(Task job)
    {
        _progress.RequestCancel();
        _progress.RequestCancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitAsync(TimeoutLimit));
        Assert.Equal(ExportStage.Canceled, _progress.Read().Stage);
        Assert.False(_progress.Read().IsBusy);
        Assert.False(_progress.Read().CanCancel);
        Assert.Single(_folder.GetFileSystemInfos());
        Assert.Equal("completed", File.ReadAllText(Original));
    }

    [Theory(Timeout = 40000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingPngWriteClosesBeforeScratchCleanup(bool sequence)
    {
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        var job = Run(sequence ? OutputKind.PngSequence : OutputKind.IntroPng, async (snapshot, path, token) =>
        {
            async ValueTask Write(int index, ReadOnlyMemory<byte> pixels, CancellationToken stop)
            {
                writes++;
                await using var stream = new FileStream(Path.Combine(path, $"{index}.png"), FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
                await stream.WriteAsync(pixels[..4096], stop);
                if (sequence && index == 0) return;
                writing.SetResult();
                await Task.Delay(Timeout.Infinite, stop);
            }
            if (sequence) await snapshot.StreamPngSequenceAsync(Write);
            else
            {
                var pixels = new byte[snapshot.Size.ByteCount];
                snapshot.RenderPng(0, pixels);
                await Write(0, pixels, token);
            }
        });
        try { await writing.Task.WaitAsync(TimeoutLimit); }
        finally { _progress.RequestCancel(); }
        await CheckCanceled(job);
        Assert.Equal(sequence ? 2 : 1, writes);
    }

    [Theory(Timeout = 40000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDuringValidationDiscardsStageOrReportsCleanupFailure(bool locked)
    {
        var validating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FileStream? retained = null;
        var job = Run(OutputKind.IntroPng, async (snapshot, path, token) =>
        {
            var pixels = new byte[snapshot.Size.ByteCount];
            snapshot.RenderPng(0, pixels);
            string file = Path.Combine(path, "frame.bgra");
            await File.WriteAllBytesAsync(file, pixels, token);
            if (locked) retained = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var input = File.OpenRead(file);
            byte[] row = new byte[snapshot.Size.Stride];
            await input.ReadExactlyAsync(row, token);
            Assert.True(pixels.AsSpan(0, row.Length).SequenceEqual(row));
            validating.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        try
        {
            await validating.Task.WaitAsync(TimeoutLimit);
            Assert.Equal(ExportStage.Finishing, _progress.Read().Stage);
            if (!locked) await CheckCanceled(job);
            else
            {
                _progress.RequestCancel();
                var error = await Assert.ThrowsAsync<IOException>(() => job.WaitAsync(TimeoutLimit));
                Assert.Contains("remove temporary", error.Message);
                Assert.DoesNotContain(_folder.FullName, error.ToString());
                Assert.Equal(ExportStage.Failed, _progress.Read().Stage);
                Assert.False(_progress.Read().IsBusy);
                Assert.Equal("completed", File.ReadAllText(Original));
            }
        }
        finally
        {
            _progress.RequestCancel();
            retained?.Dispose();
        }
    }

    [Theory(Timeout = 40000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationJoinsBlockedEncoderOrProbeBeforeReturning(bool probe)
    {
        string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = Run(OutputKind.Video, async (snapshot, path, token) =>
        {
            string signal = Path.Combine(path, "started");
            void Block(ProcessStartInfo start)
            {
                start.FileName = shell;
                start.Environment["SIGNAL"] = signal;
                start.Environment["PARTIAL"] = probe ? Path.Combine(path, "check.tmp") : start.ArgumentList[^1];
                start.ArgumentList.Clear();
                const string script = """
                    [IO.File]::WriteAllText($env:PARTIAL, 'partial')
                    [IO.File]::WriteAllText($env:SIGNAL + '.tmp', [string]$PID)
                    [IO.File]::Move($env:SIGNAL + '.tmp', $env:SIGNAL)
                    Start-Sleep -Seconds 90
                    """;
                foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
                    start.ArgumentList.Add(arg);
                ready.SetResult(signal);
            }

            string video = Path.Combine(path, "trip.mp4");
            if (probe)
            {
                await File.WriteAllTextAsync(video, "staged", token);
                await new VideoToolProbe(Block, TimeSpan.FromMinutes(1)).CheckAsync("", shell, token);
            }
            else await snapshot.StreamVideoAsync(new FFmpegEncoder(shell, Block), video);
        });

        try
        {
            string signal = await ready.Task.WaitAsync(TimeoutLimit);
            using var timeout = new CancellationTokenSource(TimeoutLimit);
            while (!File.Exists(signal) || (!probe && _progress.Read().Rendered < 2))
                await Task.Delay(20, timeout.Token);
            using var child = Process.GetProcessById(int.Parse(File.ReadAllText(signal)));
            Assert.False(child.HasExited);
            await CheckCanceled(job);
            Assert.True(child.HasExited);
        }
        finally
        {
            _progress.RequestCancel();
            try { await job.WaitAsync(TimeoutLimit); }
            catch (OperationCanceledException) { }
        }
    }
}
