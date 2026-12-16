using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Infrastructure;

// Forward-only view over a caller-owned stream. Check even when the source length changes.
public sealed class LimitedInputStream : Stream
{
    private readonly Stream _source;
    private readonly ResourceLimits _limits;
    private readonly InputKind _kind;
    private long _remaining;
    private bool _disposed;

    public LimitedInputStream(Stream source, InputKind kind, ResourceLimits limits)
    {
        _source = source;
        _limits = limits;
        _kind = kind;
        _remaining = limits.FileBytes(kind);
        if (source.CanSeek)
            limits.CheckFile(kind, checked(source.Length - source.Position));
    }

    public override bool CanRead => !_disposed && _source.CanRead;
    public override bool CanWrite => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    private int RequestSize(int requested)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Permit one extra byte to distinguish exact EOF from a truncated input.
        return (int)Math.Min(requested, _remaining + 1);
    }

    private int Count(int read)
    {
        if (read > _remaining)
        {
            _disposed = true;
            throw new InvalidDataException($"{_kind} exceeds {_limits.FileBytes(_kind):N0} bytes. Reduce the input or review Settings.");
        }
        _remaining -= read;
        return read;
    }

    public override int Read(Span<byte> buffer) =>
        Count(_source.Read(buffer[..RequestSize(buffer.Length)]));

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _source.ReadAsync(buffer[..RequestSize(buffer.Length)], cancellationToken).ConfigureAwait(false);
        return Count(read);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
