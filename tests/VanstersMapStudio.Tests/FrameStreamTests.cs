using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class FrameStreamTests
{
    private static readonly FrameSize Size = new(8, 8);

    private sealed class Encoder(Func<FrameSource, CancellationToken, Task> consume) : IVideoEncoder
    {
        public Task EncodeAsync(VideoSpec video, FrameSource source, string outputPath, CancellationToken token) =>
            consume(source, token);
    }

    [Theory(Timeout = 30000)]
    [InlineData(false, 6)]
    [InlineData(true, 6)]
    [InlineData(false, 10000)]
    [InlineData(true, 10000)]
    public async Task SlowSinkKeepsItsBorrowedFrameAndLimitsAllLiveBuffers(bool video, int count)
    {
        int written = 0, rendered = 0;
        var buffers = new HashSet<byte[]>();
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Draw(int index, Span<byte> pixels, CancellationToken token)
        {
            Assert.Equal(rendered++, index);
            Assert.InRange(rendered - Volatile.Read(ref written), 1, FrameStream.BufferCount);
            pixels.Fill((byte)index);
            if (index == 1) second.SetResult();
        }

        async ValueTask Write(int index, ReadOnlyMemory<byte> frame, CancellationToken token)
        {
            Assert.Equal(written, index);
            Assert.Equal(Size.ByteCount, frame.Length);
            Assert.True(MemoryMarshal.TryGetArray(frame, out var segment));
            buffers.Add(segment.Array!);
            Assert.True(buffers.Count <= FrameStream.BufferCount);
            if (index == 0)
            {
                await second.Task.WaitAsync(token);
                Assert.Equal(2, Volatile.Read(ref rendered));
            }
            if (index % 17 == 0) await Task.Yield();
            Assert.True(frame.Span.IndexOfAnyExcept((byte)index) < 0);
            Interlocked.Increment(ref written);
        }

        if (video)
        {
            var encoder = new Encoder(async (read, stop) =>
            {
                for (int i = 0; i < count; i++) await Write(i, await read(i, stop), stop);
            });
            await FrameStream.EncodeAsync(new(Size, count, 30, 1), Draw, encoder, "unused");
        }
        else await FrameStream.WritePngSequenceAsync(Size, count, Draw, Write);
        Assert.Equal(count, rendered);
        Assert.Equal(count, written);
        Assert.Equal(2, buffers.Count);
    }

    [Fact(Timeout = 10000)]
    public async Task BrokenWriterInterruptsAndJoinsInFlightRender()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool exited = false;
        void Draw(int index, Span<byte> pixels, CancellationToken token)
        {
            if (index == 0) return;
            started.SetResult();
            try
            {
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
            }
            finally { exited = true; }
        }

        var error = await Assert.ThrowsAsync<IOException>(() => FrameStream.WritePngSequenceAsync(Size, 5, Draw,
            async (_, _, token) =>
            {
                await started.Task.WaitAsync(token);
                throw new IOException("Disk full");
            }));
        Assert.Equal("Disk full", error.Message);
        Assert.True(exited);
    }

    [Fact(Timeout = 10000)]
    public async Task RenderFailureInterruptsBlockedEncoderAndPreservesTheCause()
    {
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var encoder = new Encoder(async (read, token) =>
        {
            await read(0, token);
            writing.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        });
        var failure = new InvalidDataException("Render failed");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            FrameStream.EncodeAsync(new(Size, 20, 30, 1), (index, _, token) =>
            {
                if (index == 0) return;
                writing.Task.Wait(token);
                throw failure;
            }, encoder, "unused"));
        Assert.Same(failure, error);
    }

    [Fact(Timeout = 10000)]
    public async Task VideoRenderFailureRedactsTheSourcePath()
    {
        var encoder = new Encoder(async (read, token) => { await read(0, token); });
        var error = await Assert.ThrowsAsync<EncoderException>(() =>
            FrameStream.EncodeAsync(new(Size, 5, 30, 1), (_, _, _) => throw new IOException(@"C:\private.gpx"),
                encoder, "unused"));
        Assert.Contains("frame 0", error.Message);
        Assert.DoesNotContain("private", error.ToString());
    }

    [Fact(Timeout = 10000)]
    public async Task CancellationReleasesAFullQueueWithoutRequestingAnotherFrame()
    {
        using var cancel = new CancellationTokenSource();
        var full = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var task = FrameStream.WritePngSequenceAsync(Size, int.MaxValue, (_, _, _) =>
        {
            if (Interlocked.Increment(ref calls) == 2) full.SetResult();
        }, async (_, _, token) => await Task.Delay(Timeout.Infinite, token), cancel.Token);
        await full.Task;
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(2, calls);
    }

    [Theory(Timeout = 10000)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task EncoderCannotSkipFramesOrReturnEarly(int first)
    {
        var encoder = new Encoder(async (read, token) => { await read(first, token); });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FrameStream.EncodeAsync(new(Size, 5, 30, 1), (_, _, _) => { }, encoder, "unused"));
    }

    [Fact(Timeout = 30000)]
    public async Task PngSequencePassesStraightAlphaInOrderToTheAwaitedWriter()
    {
        var project = new AdventureProject("Test", AdventureActivity.Hiking, "Trail", "North")
        {
            RouteSegments = [[new(-75.002, 46), new(-75, 46.001), new(-74.998, 46)]]
        };
        project.SetOutput(0.2m, ExportPreset.Default);
        project.SetLayers(project.Layers with { Background = new(false, 100) });
        int received = 0;
        Assert.True(await ExportSnapshot.RunAsync(project, Path.GetTempPath(), new ResourceLimits(new()), null,
            _ => throw new Exception(), async (job, token) =>
            {
                Assert.Equal(FrameStream.BufferCount, job.Preflight.Buffers);
                await job.StreamPngSequenceAsync(async (index, frame, stop) =>
                {
                    Assert.Equal(received++, index);
                    await Task.Yield();
                    var decoded = PngAlphaTests.EncodeAndDecode(job.Size, frame.ToArray());
                    Assert.Equal(0, decoded[3]);
                    Assert.True(frame.Span.SequenceEqual(decoded));
                });
            }, kind: OutputKind.PngSequence, confirmLarge: _ => true));
        Assert.Equal(6, received);
    }
}
