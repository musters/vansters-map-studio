using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio;

internal static class IconDecoder
{
    private const int MaximumSide = 1024;
    internal static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    internal static IconImage Decode(byte[] bytes, ResourceLimits limits, CancellationToken token, bool? svg = null)
    {
        token.ThrowIfCancellationRequested();
        bool png = bytes.AsSpan().StartsWith(Signature);
        if (svg is bool expectSvg && expectSvg == png) throw new InvalidDataException("Icon contents do not match the file extension.");
        if (!png) return SafeSvg.Decode(bytes, limits, token);
        using var input = ValidatePng(bytes, limits, token, new MemoryStream(bytes.Length));
        var decoder = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        return Pixels(new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Pbgra32, null, 0), limits);
    }

    internal static void CheckSize(int width, int height, ResourceLimits limits)
    {
        if (width > MaximumSide || height > MaximumSide)
            throw new InvalidDataException("Icon dimensions must be at most 1024 × 1024 pixels.");
        limits.CheckRaster(width, height, FrameSize.BytesPerPixel);
    }

    internal static IconImage Pixels(BitmapSource source, ResourceLimits limits)
    {
        var size = new FrameSize(source.PixelWidth, source.PixelHeight);
        CheckSize(size.Width, size.Height, limits);
        var bytes = new byte[size.ByteCount];
        source.CopyPixels(bytes, size.Stride, 0);
        for (int i = 3; i < bytes.Length; i += FrameSize.BytesPerPixel)
            if (bytes[i] != 0) return new IconImage(size, [.. bytes]);
        throw new InvalidDataException("The icon is fully transparent.");
    }

    // Check dimensions before WIC allocates a surface. Keep only image data, palette
    // and transparency so compressed metadata never reaches the decoder.
    internal static MemoryStream ValidatePng(ReadOnlySpan<byte> bytes, ResourceLimits limits, CancellationToken token,
        MemoryStream clean, bool map = false, bool export = false)
    {
        const int overhead = 12;
        clean.Write(Signature);
        var rest = bytes[Signature.Length..];
        bool header = false, data = false;
        while (rest.Length >= overhead)
        {
            token.ThrowIfCancellationRequested();
            int length = BinaryPrimitives.ReadInt32BigEndian(rest);
            if (length < 0 || length > rest.Length - overhead) break;
            var type = rest.Slice(4, 4);
            var chunk = rest[..(length + overhead)];
            rest = rest[chunk.Length..];
            if (Crc(chunk[4..^4], token) != BinaryPrimitives.ReadUInt32BigEndian(chunk[^4..])) break;
            if (!header)
            {
                if (!type.SequenceEqual("IHDR"u8) || length != 13) break;
                int width = BinaryPrimitives.ReadInt32BigEndian(chunk[8..]);
                int height = BinaryPrimitives.ReadInt32BigEndian(chunk[12..]);
                if (map) limits.CheckRaster(width, height, FrameSize.BytesPerPixel);
                else CheckSize(width, height, limits);
                header = true;
            }
            else if (type.SequenceEqual("IDAT"u8)) data = true;
            else if (type.SequenceEqual("IEND"u8))
            {
                if (!data || length != 0 || !rest.IsEmpty) break;
                clean.Write(chunk);
                clean.SetLength(clean.Position);
                clean.Position = 0;
                return clean;
            }
            else if (!type.SequenceEqual("PLTE"u8) && !type.SequenceEqual("tRNS"u8))
            {
                if (type[0] < 'a' || type.SequenceEqual("acTL"u8)) break;
                // Imports discard ancillary chunks. Exports publish the original bytes.
                if (export && !type.SequenceEqual("pHYs"u8) && !type.SequenceEqual("sRGB"u8) &&
                    !type.SequenceEqual("gAMA"u8) && !type.SequenceEqual("cHRM"u8))
                    throw new InvalidDataException("Unexpected metadata in the exported PNG.");
                continue;
            }
            clean.Write(chunk);
        }
        clean.Dispose();
        throw new InvalidDataException("Select a valid, complete, static PNG.");
    }

    private static uint Crc(ReadOnlySpan<byte> data, CancellationToken token)
    {
        const uint reversedPolynomial = 0xedb88320;
        uint crc = uint.MaxValue;
        for (int i = 0; i < data.Length; i++)
        {
            if (i % 65536 == 0) token.ThrowIfCancellationRequested();
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : reversedPolynomial);
        }
        return ~crc;
    }
}
