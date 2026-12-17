using System;
using System.Buffers;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.ViewModels;

public static class PreviewBitmap
{
    private const double BitmapDpi = 96;

    public static BitmapSource Render(IFrameRenderer renderer, FrameScene scene, FrameCamera camera,
        FrameSize size, FrameState state, CancellationToken token = default) =>
        Render(renderer, scene, camera, size, state, out _, token);

    public static BitmapSource Render(IFrameRenderer renderer, FrameScene scene, FrameCamera camera,
        FrameSize size, FrameState state, out FontManifest fonts, CancellationToken token = default)
    {
        var pixels = ArrayPool<byte>.Shared.Rent(size.ByteCount);
        try
        {
            fonts = renderer.Render(scene, camera, size, state, pixels.AsSpan(0, size.ByteCount), token);
            token.ThrowIfCancellationRequested();
            var bitmap = BitmapSource.Create(size.Width, size.Height, BitmapDpi, BitmapDpi,
                PixelFormats.Pbgra32, null, pixels, size.Stride);
            bitmap.Freeze();
            return bitmap;
        }
        finally { ArrayPool<byte>.Shared.Return(pixels, clearArray: true); }
    }
}
