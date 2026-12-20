using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Export;

public delegate void FrameRender(int index, Span<byte> destination, CancellationToken token);

// Borrow straight BGRA until the returned operation completes. Do not retain the memory.
public delegate ValueTask PngFrameWriter(int index, ReadOnlyMemory<byte> pixels, CancellationToken token);

public static class FrameStream
{
    public const int BufferCount = 2;

    public static Task EncodeAsync(VideoSpec video, FrameRender render, IVideoEncoder encoder, string outputPath,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        ArgumentNullException.ThrowIfNull(render);
        void Draw(int index, Span<byte> pixels, CancellationToken stop)
        {
            try { render(index, pixels, stop); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Rendering now runs outside the encoder's frame-read error boundary.
                throw new EncoderException($"Unable to read frame {index}.");
            }
        }
        return RunAsync(video.Size, video.FrameCount, Draw,
            (source, stop) => encoder.EncodeAsync(video, source, outputPath, stop), token);
    }

    public static Task WritePngSequenceAsync(FrameSize size, int count, FrameRender render, PngFrameWriter write,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        return RunAsync(size, count, render, async (source, stop) =>
        {
            for (int index = 0; index < count; index++)
            {
                var pixels = await source(index, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                await write(index, pixels, stop).ConfigureAwait(false);
            }
        }, token);
    }

    private static async Task RunAsync(FrameSize size, int count, FrameRender render,
        Func<FrameSource, CancellationToken, Task> consume, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(render);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        int bytes = size.ByteCount;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, Array.MaxLength);

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stop = lifetime.Token;
        using var available = new SemaphoreSlim(BufferCount, BufferCount);
        var slots = new byte[BufferCount][];
        var ready = Channel.CreateBounded<int>(new BoundedChannelOptions(BufferCount)
        {
            SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait
        });
        int next = 0, reading = 0;
        var producer = Task.Run(ProduceAsync);
        try
        {
            await consume(ReadAsync, stop).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if (next != count) throw new InvalidOperationException("The output stopped before receiving every frame.");
        }
        finally
        {
            try
            {
                try { if (next != count) lifetime.Cancel(); }
                finally { await producer.ConfigureAwait(false); }
            }
            finally { Array.Clear(slots); }
        }

        async Task ProduceAsync()
        {
            try
            {
                for (int index = 0; index < count; index++)
                {
                    // The slot stays reserved through rendering, queueing and the sink's write.
                    await available.WaitAsync(stop).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    var buffer = slots[index % BufferCount] ??= new byte[bytes];
                    render(index, buffer, stop);
                    stop.ThrowIfCancellationRequested();
                    await ready.Writer.WriteAsync(index, stop).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch
            {
                // Interrupt an encoder blocked on a full pipe. Awaiting this task
                // above preserves the original rendering failure.
                lifetime.Cancel();
                throw;
            }
            finally { ready.Writer.TryComplete(); }
        }

        async ValueTask<ReadOnlyMemory<byte>> ReadAsync(int index, CancellationToken request)
        {
            if (Interlocked.Exchange(ref reading, 1) != 0)
                throw new InvalidOperationException("Request only one frame at a time.");
            try
            {
                stop.ThrowIfCancellationRequested();
                request.ThrowIfCancellationRequested();
                if (index != next || index >= count)
                    throw new InvalidOperationException("Request every frame once in ascending order.");
                // FrameSource permits reuse only when the next request arrives.
                if (index > 0) available.Release();
                using var linked = request.CanBeCanceled && request != stop
                    ? CancellationTokenSource.CreateLinkedTokenSource(request, stop) : null;
                int delivered = await ready.Reader.ReadAsync(linked?.Token ?? stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                next++;
                return slots[delivered % BufferCount];
            }
            catch (ChannelClosedException) when (stop.IsCancellationRequested)
            {
                throw new OperationCanceledException(stop);
            }
            finally { Volatile.Write(ref reading, 0); }
        }
    }
}
