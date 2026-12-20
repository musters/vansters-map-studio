using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class PngAlphaTests
{
    [Fact]
    public void FiveRedStripsPreserveEveryAlphaAndCompositeOverBlackAndWhite()
    {
        var size = new FrameSize(960, 720);
        byte[] levels = [0, 1, 128, 254, 255];
        int stripWidth = size.Width / levels.Length;
        var pixels = new byte[size.ByteCount];
        for (int i = 0; i < pixels.Length; i += FrameSize.BytesPerPixel)
        {
            int x = i % size.Stride / FrameSize.BytesPerPixel;
            pixels[i + 2] = pixels[i + 3] = levels[x / stripWidth];
        }

        byte[] decoded = RoundTrip(size, pixels);
        for (int i = 0; i < decoded.Length; i += FrameSize.BytesPerPixel)
        {
            int alpha = pixels[i + 3];
            CheckAlpha(alpha, decoded[i + 3]);
            for (int channel = 0; channel < 3; channel++)
            {
                int black = channel == 2 ? alpha : 0;
                CheckComposite(decoded[i + channel], decoded[i + 3], 0, black);
                CheckComposite(decoded[i + channel], decoded[i + 3], 255, black + 255 - alpha);
            }
        }
    }

    [Fact]
    public void DecodedDiagonalMatchesNativeRenderingOverBothBackgrounds()
    {
        var size = new FrameSize(256, 128);
        var stroke = new RouteStroke([RenderingScene.At(-105, -43), RenderingScene.At(106, 51)],
            new Rgba(230, 70, 64), 7);
        var renderer = new Direct2DFrameRenderer();
        byte[] Render(Rgba background)
        {
            var frame = new byte[size.ByteCount];
            renderer.Render(new FrameScene(background, [stroke]), new FrameCamera(RenderingScene.Center, 1),
                size, new FrameState(0, []), frame);
            return frame;
        }

        var source = Render(default);
        var decoded = RoundTrip(size, source);
        var black = Render(new Rgba(0, 0, 0));
        var white = Render(new Rgba(255, 255, 255));
        int edges = 0;
        for (int i = 0; i < decoded.Length; i += FrameSize.BytesPerPixel)
        {
            byte alpha = decoded[i + 3];
            CheckAlpha(source[i + 3], alpha);
            if (alpha is > 0 and < 255)
                edges++;
            for (int channel = 0; channel < 3; channel++)
            {
                CheckComposite(decoded[i + channel], alpha, 0, black[i + channel]);
                CheckComposite(decoded[i + channel], alpha, 255, white[i + channel]);
            }
        }
        Assert.True(edges > 0);
    }

    [Fact]
    public void EveryValidChannelRoundsToNearestAndHiddenColorIsCleared()
    {
        byte[] pixel = new byte[FrameSize.BytesPerPixel];
        var size = new FrameSize(1, 1);
        for (int alpha = 1; alpha <= 255; alpha++)
        {
            for (int color = 0; color <= alpha; color++)
            {
                pixel[0] = pixel[1] = pixel[2] = (byte)color;
                pixel[3] = (byte)alpha;
                PngPixels.ConvertToStraightBgra(size, pixel);
                byte expected = (byte)Math.Round(color * 255m / alpha, MidpointRounding.AwayFromZero);
                Assert.Equal(expected, pixel[0]);
                Assert.Equal(expected, pixel[1]);
                Assert.Equal(expected, pixel[2]);
                Assert.Equal(alpha, pixel[3]);
            }
        }
        Assert.Equal(new byte[4], RoundTrip(size, [18, 101, 255, 0]));
    }

    [Fact]
    public void RejectsInvalidFramesAndHonorsCancellation()
    {
        var size = new FrameSize(1, 1);
        Assert.Throws<ArgumentException>(() => PngPixels.ConvertToStraightBgra(size, new byte[3]));
        Assert.Throws<ArgumentException>(() => PngPixels.ConvertToStraightBgra(size, new byte[5]));
        Assert.Throws<ArgumentException>(() => PngPixels.ConvertToStraightBgra(size, new byte[] { 0, 2, 0, 1 }));
        Assert.Throws<OperationCanceledException>(() =>
            PngPixels.ConvertToStraightBgra(size, new byte[4], new CancellationToken(true)));
    }

    [Fact]
    public void OpaqueWhiteUsesPremultipliedCoverageBeforeEncoding()
    {
        byte[] pixels = [0, 0, 0, 0, 0, 0, 128, 128, 70, 80, 90, 255];
        PngPixels.ConvertToStraightBgra(new(3, 1), pixels, opaqueWhite: true);
        Assert.Equal(new byte[] { 255, 255, 255, 255, 127, 127, 255, 255, 70, 80, 90, 255 }, pixels);
    }

    private static byte[] RoundTrip(FrameSize size, byte[] source)
    {
        byte[] pixels = (byte[])source.Clone();
        PngPixels.ConvertToStraightBgra(size, pixels);
        return EncodeAndDecode(size, pixels);
    }

    internal static byte[] EncodeAndDecode(FrameSize size, byte[] pixels)
    {
        const double dpi = 96;
        const int pngColorTypeOffset = 25;
        const byte rgba = 6;
        var bitmap = BitmapSource.Create(size.Width, size.Height, dpi, dpi, PixelFormats.Bgra32,
            null, pixels, size.Stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        Assert.Equal(rgba, stream.GetBuffer()[pngColorTypeOffset]);
        stream.Position = 0;
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(size.Width, frame.PixelWidth);
        Assert.Equal(size.Height, frame.PixelHeight);
        Assert.Equal(PixelFormats.Bgra32, frame.Format);
        var decoded = new byte[size.ByteCount];
        frame.CopyPixels(decoded, size.Stride, 0);
        return decoded;
    }

    private static void CheckAlpha(int expected, int actual)
    {
        if (Math.Abs(expected - actual) > Accuracy.AlphaChannel)
            Assert.Fail($"Expected alpha {expected}, decoded {actual}.");
    }

    private static void CheckComposite(byte color, byte alpha, int background, int expected)
    {
        int actual = (int)Math.Round((color * alpha + background * (255 - alpha)) / 255d);
        if (Math.Abs(actual - expected) > Accuracy.CompositeChannel)
            Assert.Fail($"Expected {expected} over {background}, got {actual} at alpha {alpha}.");
    }
}
