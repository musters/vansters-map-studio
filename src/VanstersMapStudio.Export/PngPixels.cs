using System;
using System.Threading;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Export;

public static class PngPixels
{
    public static FontManifest RenderStraightBgra(IFrameRenderer renderer, FrameScene scene, FrameCamera camera,
        FrameSize size, FrameState state, Span<byte> destination, CancellationToken token = default)
    {
        var fonts = renderer.Render(scene, camera, size, state, destination, token);
        ConvertToStraightBgra(size, destination, token);
        return fonts;
    }

    // Consume a private export buffer once. WIC accepts straight BGRA8 and writes
    // RGBA in the PNG. Never convert a shared preview surface in place.
    public static void ConvertToStraightBgra(FrameSize size, Span<byte> pixels,
        CancellationToken token = default)
    {
        if (pixels.Length != size.ByteCount)
            throw new ArgumentException("Expected one tightly packed BGRA frame.", nameof(pixels));

        int stride = size.Stride;
        for (int row = 0; row < pixels.Length; row += stride)
        {
            token.ThrowIfCancellationRequested();
            for (int i = row; i < row + stride; i += FrameSize.BytesPerPixel)
            {
                byte alpha = pixels[i + 3];
                if (alpha == byte.MaxValue)
                    continue;
                if (alpha == 0)
                {
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
                    continue;
                }

                pixels[i] = Straight(pixels[i], alpha);
                pixels[i + 1] = Straight(pixels[i + 1], alpha);
                pixels[i + 2] = Straight(pixels[i + 2], alpha);
            }
        }
    }

    private static byte Straight(byte channel, byte alpha)
    {
        if (channel > alpha)
            throw new ArgumentException("Premultiplied color cannot exceed alpha.");

        // Round to nearest, with ties up. Integer division alone darkens low-alpha edges.
        return (byte)((channel * byte.MaxValue + alpha / 2) / alpha);
    }
}
