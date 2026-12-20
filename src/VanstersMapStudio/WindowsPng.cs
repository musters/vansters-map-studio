using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio;

internal static class WindowsPng
{
    // WIC consumes one straight-alpha frame synchronously on the snapshot worker.
    internal static ValueTask EncodeAsync(Stream output, FrameSize size, ReadOnlyMemory<byte> pixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (pixels.Length != size.ByteCount || !MemoryMarshal.TryGetArray(pixels, out var frame) ||
            frame.Offset != 0 || frame.Array == null)
            throw new ArgumentException("Expected one packed BGRA output buffer.");
        const double dpi = 96;
        var bitmap = BitmapSource.Create(size.Width, size.Height, dpi, dpi, PixelFormats.Bgra32,
            null, frame.Array, size.Stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        token.ThrowIfCancellationRequested();
        encoder.Save(output);
        token.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
