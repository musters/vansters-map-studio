using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Export;

public sealed class VideoOutputValidator
{
    private const int MaxReport = 128 * 1024;
    private const decimal DurationTolerance = 0.001m;
    private readonly AppSettings _settings;
    private readonly IVideoToolProbe _tools;
    private readonly Action<ProcessStartInfo>? _configure;

    public VideoOutputValidator(AppSettings settings) : this(settings, new VideoToolProbe(), null) { }

    internal VideoOutputValidator(AppSettings settings, IVideoToolProbe tools, Action<ProcessStartInfo>? configure)
    {
        _settings = settings;
        _tools = tools;
        _configure = configure;
    }

    public async Task CheckToolsAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tools = await _tools.CheckAsync(_settings.FFmpegPath, _settings.FFprobePath, token).ConfigureAwait(false);
        if (!tools.CanEncodeH264)
            throw new InvalidDataException($"FFmpeg is unavailable. {tools.FFmpeg.Problem} Check Settings.");
        if (!tools.CanInspectVideo)
            throw new InvalidDataException($"ffprobe is unavailable. {tools.FFprobe.Problem} Check Settings.");
    }

    public async Task ValidateAsync(string path, VideoSpec video, FrameRender render, CancellationToken token)
    {
        await CheckToolsAsync(token).ConfigureAwait(false);
        if (video.FrameCount < 1 || video.RateNumerator < 1 || video.RateDenominator < 1 ||
            video.Size.Width % 2 != 0 || video.Size.Height % 2 != 0)
            throw new InvalidDataException("Invalid video dimensions or timing.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        string operation = "ffprobe inspection";
        try
        {
            path = Path.GetFullPath(path);
            await using var media = File.OpenRead(path);
            byte[] header = new byte[12];
            await media.ReadExactlyAsync(header, limit.Token).ConfigureAwait(false);
            if (!header.AsSpan(4, 4).SequenceEqual("ftyp"u8) || header.AsSpan(8, 4).SequenceEqual("qt  "u8))
                throw new InvalidDataException("Expected an MP4 container.");
            await RunAsync(_settings.FFprobePath,
                ["-v", "error", "-protocol_whitelist", "file", "-f", "mov", "-count_frames",
                    "-show_streams", "-show_format", "-of", "json", "-i", path], async (output, stop) =>
            {
                var report = new byte[MaxReport + 1];
                int length = await output.ReadAtLeastAsync(report, report.Length, false, stop).ConfigureAwait(false);
                if (length > MaxReport) throw new InvalidDataException("Video inspection report too large.");
                CheckReport(report.AsMemory(0, length), video);
            }, limit.Token).ConfigureAwait(false);

            operation = "FFmpeg decoding";
            int[] indices = new[] { 0, video.FrameCount / 2, video.FrameCount - 1 }.Distinct().ToArray();
            string select = string.Join("+", indices.Select(i => FormattableString.Invariant($"eq(n,{i})")));
            await RunAsync(_settings.FFmpegPath,
                ["-nostdin", "-v", "error", "-xerror", "-protocol_whitelist", "file", "-f", "mov", "-i", path,
                    // Pack selected samples contiguously so rawvideo never fills the gaps with duplicates.
                    "-map", "0:v:0", "-vf", $"select='{select}',setpts=N/FRAME_RATE/TB", "-pix_fmt", "yuv420p",
                    "-f", "rawvideo", "pipe:1"], async (output, stop) =>
            {
                var reference = new byte[video.Size.ByteCount];
                var frame = new byte[reference.Length / 8 * 3];
                foreach (int index in indices)
                {
                    await output.ReadExactlyAsync(frame, stop).ConfigureAwait(false);
                    render(index, reference, stop);
                    CheckSample(video.Size, frame, reference, index, stop);
                }
                if (await output.ReadAsync(frame.AsMemory(0, 1), stop).ConfigureAwait(false) != 0)
                    throw new InvalidDataException("Unexpected decoded video data.");
            }, limit.Token).ConfigureAwait(false);
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (Exception) when (limit.IsCancellationRequested) { throw new InvalidDataException($"{operation} timed out. Check the tool in Settings."); }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"{operation} failed. Check the file and the tool in Settings.");
        }
    }

    internal static void CheckReport(ReadOnlyMemory<byte> bytes, VideoSpec video)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            var streams = document.RootElement.GetProperty("streams");
            var format = document.RootElement.GetProperty("format");
            if (streams.GetArrayLength() != 1 || !Duration(format) ||
                format.GetProperty("format_name").GetString()?.Split(',').Contains("mp4") != true)
                throw new InvalidDataException("Expected one MP4 video stream at the scheduled duration.");
            var stream = streams[0];
            CheckLocationTags(format);
            CheckLocationTags(stream);
            string? Field(string key) => stream.GetProperty(key).GetString();
            bool Rate(string key)
            {
                string[]? pair = Field(key)?.Split('/');
                return pair?.Length == 2 &&
                    int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                    int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out int d) &&
                    n > 0 && d > 0 && (long)n * video.RateDenominator == (long)d * video.RateNumerator;
            }
            string count = video.FrameCount.ToString(CultureInfo.InvariantCulture);
            if (Field("codec_type") != "video" || Field("codec_name") != "h264" || Field("pix_fmt") != "yuv420p" ||
                stream.GetProperty("width").GetInt32() != video.Size.Width ||
                stream.GetProperty("height").GetInt32() != video.Size.Height ||
                !Rate("avg_frame_rate") || !Rate("r_frame_rate") || Field("nb_frames") != count ||
                Field("nb_read_frames") != count || !Duration(stream))
                throw new InvalidDataException("Video codec, dimensions or timing differ from the selected output.");
            if (Field("color_range") != "tv" || Field("color_space") != "bt709" ||
                Field("color_transfer") != "bt709" || Field("color_primaries") != "bt709" ||
                (stream.TryGetProperty("side_data_list", out var side) && side.GetArrayLength() != 0))
                throw new InvalidDataException("Expected limited-range Rec.709 SDR video without extra display metadata.");
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Missing or malformed video inspection fields.");
        }

        static void CheckLocationTags(JsonElement item)
        {
            if (!item.TryGetProperty("tags", out var tags)) return;
            foreach (var tag in tags.EnumerateObject())
                if (tag.Name.Contains("location", StringComparison.OrdinalIgnoreCase) ||
                    tag.Name.Contains("gps", StringComparison.OrdinalIgnoreCase) ||
                    tag.Name.Contains("latitude", StringComparison.OrdinalIgnoreCase) ||
                    tag.Name.Contains("longitude", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unexpected location metadata in the video.");
        }

        bool Duration(JsonElement item) =>
            decimal.TryParse(item.GetProperty("duration").GetString(), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out decimal seconds) && seconds > 0 &&
            Math.Abs(seconds - (decimal)video.FrameCount * video.RateDenominator / video.RateNumerator) <= DurationTolerance;
    }

    private async Task RunAsync(string exe, string[] args, Func<Stream, CancellationToken, Task> read, CancellationToken token)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        start.Environment.Remove("FFREPORT");
        _configure?.Invoke(start);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidDataException("Could not start video validation.");
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) when (process.HasExited) { }
        }
        using var registration = token.Register(() =>
        {
            try { Stop(); }
            catch (Exception e) when (e is Win32Exception or AggregateException) { }
        });
        using var output = process.StandardOutput;
        using var errors = process.StandardError;
        var drain = DrainErrorsAsync(errors.BaseStream);
        try
        {
            process.StandardInput.Close();
            await read(output.BaseStream, token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || await drain.ConfigureAwait(false))
                throw new InvalidDataException($"{(exe == _settings.FFprobePath ? "ffprobe inspection" : "FFmpeg decoding")} failed. Check the tool in Settings.");
        }
        finally
        {
            Stop();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await drain.ConfigureAwait(false);
        }
    }

    // Both tools run at error level. Some damaged streams still produce a zero exit code.
    private static async Task<bool> DrainErrorsAsync(Stream stream)
    {
        bool reported = false;
        var buffer = new byte[4096];
        while (await stream.ReadAsync(buffer).ConfigureAwait(false) != 0) reported = true;
        return reported;
    }

    private static readonly byte[] Srgb = Enumerable.Range(0, 4097).Select(i =>
    {
        double sample = i / 4096d;
        double linear = sample < 0.081 ? sample / 4.5 : Math.Pow((sample + 0.099) / 1.099, 1 / 0.45);
        double value = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return (byte)Math.Round(value * 255);
    }).ToArray();

    internal static void CheckSample(FrameSize size, byte[] yuv, byte[] expected, int index, CancellationToken token)
    {
        const int maxMeanError = 4, tile = 32, maxTileBias = 12;
        int plane = size.ByteCount / 4;
        long b = 0, g = 0, r = 0;
        for (int top = 0; top < size.Height; top += tile)
        {
            token.ThrowIfCancellationRequested();
            int bottom = Math.Min(top + tile, size.Height);
            for (int left = 0; left < size.Width; left += tile)
            {
                int right = Math.Min(left + tile, size.Width);
                int db = 0, dg = 0, dr = 0;
                for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int p = y * size.Width + x;
                    int c = plane + (y / 2) * (size.Width / 2) + x / 2;
                    double luma = (yuv[p] - 16) / 219d;
                    double cb = (yuv[c] - 128) / 224d, cr = (yuv[c + plane / 4] - 128) / 224d;
                    double red = luma + 1.5748 * cr, blue = luma + 1.8556 * cb;
                    double green = (luma - 0.2126 * red - 0.0722 * blue) / 0.7152;
                    int blueError = Convert(blue) - expected[p * 4];
                    int greenError = Convert(green) - expected[p * 4 + 1];
                    int redError = Convert(red) - expected[p * 4 + 2];
                    b += Math.Abs(blueError);
                    g += Math.Abs(greenError);
                    r += Math.Abs(redError);
                    db += blueError;
                    dg += greenError;
                    dr += redError;
                }
                // Signed tile averages tolerate chroma shared across an edge but catch a missing local feature.
                int pixels = (right - left) * (bottom - top);
                if (Math.Max(Math.Abs(db), Math.Max(Math.Abs(dg), Math.Abs(dr))) > pixels * maxTileBias)
                    throw new InvalidDataException($"Decoded video patch differs at frame {index}, pixel {left},{top}.");
            }
        }
        if (Math.Max(b, Math.Max(g, r)) > (long)plane * maxMeanError)
            throw new InvalidDataException($"Decoded video differs from the rendering at frame {index}.");

        static byte Convert(double value) => Srgb[(int)Math.Round(Math.Clamp(value, 0, 1) * 4096)];
    }
}
