using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;

namespace VanstersMapStudio;

public static class PngOutputValidator
{
    public static string FrameName(int index, int count = 1)
    {
        const int minimumDigits = 6;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        int digits = Math.Max(minimumDigits, count.ToString(invariant).Length);
        return "frame" + checked(index + 1).ToString("D" + digits.ToString(invariant), invariant) + ".png";
    }

    public static async Task ValidateAsync(string path, FrameSize size, ResourceLimits limits, FrameRender render,
        int? sequenceCount, int stillIndex, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int count = sequenceCount ?? 1;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        limits.CheckRaster(size.Width, size.Height, FrameSize.BytesPerPixel);
        if (sequenceCount != null)
        {
            int found = 0;
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                token.ThrowIfCancellationRequested();
                if (++found > count || (File.GetAttributes(entry) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new InvalidDataException("Unexpected PNG sequence entry.");
            }
            if (found != count) throw new InvalidDataException("Wrong PNG frame count.");
        }
        var expected = new byte[size.ByteCount];
        var row = new byte[size.Stride];
        for (int i = 0; i < count; i++)
        {
            int index = sequenceCount == null ? stillIndex : i;
            string file = sequenceCount == null ? path : Path.Combine(path, FrameName(i, count));
            token.ThrowIfCancellationRequested();
            if (!File.Exists(file)) throw new InvalidDataException($"Missing PNG frame {index}.");
            render(index, expected, token);
            await using var input = File.OpenRead(file);
            limits.CheckFile(InputKind.Raster, input.Length);
            if (input.Length < 33 || input.Length > Math.Min(Array.MaxLength, 2L * size.ByteCount + 65536))
                throw new InvalidDataException("Unexpected PNG file size.");
            byte[] data = new byte[(int)input.Length];
            await input.ReadExactlyAsync(data, token).ConfigureAwait(false);
            if (!data.AsSpan().StartsWith(IconDecoder.Signature) ||
                BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)) != size.Width ||
                BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20)) != size.Height ||
                data[24] != 8 || data[25] != 6)
                throw new InvalidDataException("Expected an 8-bit RGBA PNG at the selected dimensions.");

            using var clean = new MemoryStream(data);
            IconDecoder.ValidatePng(data, limits, token, clean, map: true, export: true);
            var decoder = new PngBitmapDecoder(clean, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            if (decoder.Frames.Count != 1 || frame.Format != PixelFormats.Bgra32 ||
                frame.PixelWidth != size.Width || frame.PixelHeight != size.Height)
                throw new InvalidDataException("Unexpected decoded PNG format.");
            for (int y = 0; y < size.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                frame.CopyPixels(new Int32Rect(0, y, size.Width, 1), row, size.Stride, 0);
                if (!row.AsSpan().SequenceEqual(expected.AsSpan(y * size.Stride, size.Stride)))
                    throw new InvalidDataException($"PNG pixels or alpha differ at frame {index}, row {y}.");
            }
        }
    }
}
