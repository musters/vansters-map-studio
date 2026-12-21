using System;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed partial class EncoderTests
{
    private const int BarCount = 8;
    private const int ChartFrames = 450;

    [InstalledEncoderFact(Timeout = 600000)]
    public Task HdSdrChart() => VerifyChartAsync(new(1920, 1080));

    [InstalledEncoderFact(Timeout = 600000)]
    public Task UhdSdrChart() => VerifyChartAsync(new(3840, 2160));

    private static byte[] RenderChart(FrameSize size)
    {
        var bars = ImmutableArray.CreateBuilder<DrawItem>();
        int width = size.Width / BarCount;
        for (int bar = 0; bar < BarCount; bar++)
        {
            int x = bar * width + width / 2 - size.Width / 2;
            var rgb = ReferenceData.ColorChart[(bar * 3)..];
            bars.Add(new RouteStroke([RenderingScene.At(x, -size.Height), RenderingScene.At(x, size.Height)],
                new Rgba(rgb[0], rgb[1], rgb[2]), width));
        }
        byte[] pixels = new byte[size.ByteCount];
        new Direct2DFrameRenderer().Render(new FrameScene(default, bars.ToImmutable()),
            new FrameCamera(RenderingScene.Center, 1), size, new FrameState(0, []), pixels);
        return pixels;
    }

    private async Task VerifyChartAsync(FrameSize size)
    {
        string path = Environment.GetEnvironmentVariable(ToolVariable)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(9));
        var chart = RenderChart(size);
        await new FFmpegEncoder(path).EncodeAsync(new(size, ChartFrames, 30, 1),
            (_, _) => new(chart), Output, limit.Token);

        // Read the decoded planes directly. The reference transform below relies
        // on neither FFmpeg's default RGB matrix nor the production lookup table.
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "-nostdin", "-hide_banner", "-nostats", "-i", Output,
                "-vf", "select='eq(n,0)+eq(n,225)+eq(n,449)',setpts=N/FRAME_RATE/TB",
                "-pix_fmt", "yuv420p", "-f", "rawvideo", "pipe:1" }
        };
        using var decoder = Process.Start(start)!;
        using var errors = decoder.StandardError;
        using var frames = decoder.StandardOutput.BaseStream;
        var diagnostics = errors.ReadToEndAsync();
        try
        {
            var frame = new byte[size.Width * size.Height * 3 / 2];
            foreach (int index in new[] { 0, 225, 449 })
            {
                await frames.ReadExactlyAsync(frame, limit.Token);
                CheckPatches(size, index, frame);
            }
            Assert.Equal(0, await frames.ReadAsync(frame.AsMemory(), limit.Token));
            await decoder.WaitForExitAsync(limit.Token);
            Assert.Equal(0, decoder.ExitCode);
            string input = (await diagnostics).Split("Stream mapping:")[0];
            string stream = input.Split('\n').First(line => line.Contains("Video: h264"));
            Assert.Matches(@"yuv420p\(tv, bt709[,\)]", stream);
            Assert.DoesNotContain("Mastering display", input, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Content light level", input, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (!decoder.HasExited)
                decoder.Kill(entireProcessTree: true);
            await decoder.WaitForExitAsync();
            await diagnostics;
        }
    }

    private void CheckPatches(FrameSize size, int index, byte[] frame)
    {
        const int halfPatch = 8;
        int peak = 0, edgePeak = 0;
        int plane = size.Width * size.Height;
        int barWidth = size.Width / BarCount;
        for (int bar = 0; bar < BarCount; bar++)
        {
            int center = bar * barWidth + barWidth / 2;
            var expected = ReferenceData.ColorChart.Slice(bar * 3, 3);
            for (int y = size.Height / 2 - halfPatch; y < size.Height / 2 + halfPatch; y++)
            for (int x = bar * barWidth; x < (bar + 1) * barWidth; x++)
            {
                int chroma = (y / 2) * (size.Width / 2) + x / 2;
                double luma = (frame[y * size.Width + x] - 16) / 219d;
                double cb = (frame[plane + chroma] - 128) / 224d;
                double cr = (frame[plane + plane / 4 + chroma] - 128) / 224d;
                double red = luma + 1.5748 * cr;
                double blue = luma + 1.8556 * cb;
                double green = (luma - 0.2126 * red - 0.0722 * blue) / 0.7152;
                ReadOnlySpan<byte> actual = [ToSrgb(red), ToSrgb(green), ToSrgb(blue)];
                // Track the two columns on either side of each internal bar boundary
                // separately. Chroma subsampling can blend neighboring colors there.
                bool edge = (bar > 0 && x % barWidth < 2) ||
                    (bar < BarCount - 1 && x % barWidth >= barWidth - 2);
                bool interior = x >= center - halfPatch && x < center + halfPatch;
                for (int c = 0; c < 3; c++)
                {
                    int delta = Math.Abs(actual[c] - expected[c]);
                    if (edge) edgePeak = Math.Max(edgePeak, delta);
                    if (interior) peak = Math.Max(peak, delta);
                }
                if (interior && !Accuracy.ChannelsMatch(expected, actual, Accuracy.DecodedChannel))
                    Assert.Fail($"Frame {index} at {x},{y} expected {Convert.ToHexString(expected)}, decoded {Convert.ToHexString(actual)}.");
            }
        }
        report.WriteLine($"Frame {index} at {size.Width} px, peak channel error {peak} in patches and {edgePeak} along edges.");
    }

    private static byte ToSrgb(double sample)
    {
        sample = Math.Clamp(sample, 0, 1);
        double linear = sample < 0.081 ? sample / 4.5 : Math.Pow((sample + 0.099) / 1.099, 1 / 0.45);
        double srgb = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return (byte)Math.Round(srgb * 255);
    }
}
