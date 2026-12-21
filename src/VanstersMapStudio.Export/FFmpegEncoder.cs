using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;

[assembly: InternalsVisibleTo("VanstersMapStudio.Tests")]

namespace VanstersMapStudio.Export;

public sealed class FFmpegEncoder : IVideoEncoder
{
    // sRGB and BT.709 share primaries. Convert through linear light before
    // forming luma and chroma. lutrgb evaluates each channel table once.
    private const string Linear = "if(lte(val/255,0.04045),val/255/12.92,pow((val/255+0.055)/1.055,2.4))";
    private const string Transfer = $"'floor(0.5+255*if(lt({Linear},0.018),4.5*{Linear},1.099*pow({Linear},0.45)-0.099))'";
    private const string SdrFilter = $"lutrgb=r={Transfer}:g={Transfer}:b={Transfer}," +
        "scale=in_range=full:out_range=tv:out_color_matrix=bt709,format=yuv420p," +
        // FFmpeg 9.1 can drop output color flags when filtered frames have unspecified tags.
        "setparams=range=tv:color_primaries=bt709:color_trc=bt709:colorspace=bt709";

    private readonly string _executable;
    private readonly IVideoToolProbe _probe = new VideoToolProbe();
    private readonly Action<ProcessStartInfo>? _configureTestProcess;

    public FFmpegEncoder(string executable)
    {
        if (string.IsNullOrEmpty(executable) || !AppSettings.IsToolPath(executable))
            throw new ArgumentException("Select a local FFmpeg executable.");
        _executable = executable;
    }

    internal FFmpegEncoder(string executable, Action<ProcessStartInfo> configureTestProcess)
        : this(executable) => _configureTestProcess = configureTestProcess;

    internal FFmpegEncoder(string executable, Action<ProcessStartInfo> configureTestProcess, IVideoToolProbe probe)
        : this(executable, configureTestProcess) => _probe = probe;

    public async Task<string> GetVersionAsync(CancellationToken token)
    {
        var tools = await _probe.CheckAsync(_executable, "", token).ConfigureAwait(false);
        if (!tools.CanEncodeH264) throw new EncoderException("Check the selected FFmpeg encoder and libx264 support.");
        return tools.FFmpeg.Version!;
    }

    public async Task EncodeAsync(VideoSpec video, FrameSource source, string outputPath,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        int bytes = video.Size.ByteCount;
        if (video.FrameCount <= 0 || video.RateNumerator <= 0 || video.RateDenominator <= 0 ||
            video.Size.Width % 2 != 0 || video.Size.Height % 2 != 0)
            throw new ArgumentException("H.264 requires positive frame count and rate and even dimensions.");

        string destination = Path.GetFullPath(outputPath);
        string stage = Path.Combine(Path.GetDirectoryName(destination)!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            if (File.Exists(destination))
                throw new EncoderException("Choose a new output filename.");
            await RunAsync(video, source, bytes, stage, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (new FileInfo(stage).Length == 0)
                throw new EncoderException("The encoder produced no video.");
            File.Move(stage, destination);
        }
        catch (IOException error) when (error is not EncoderException)
        {
            throw new EncoderException("Unable to write video. Check the output folder and choose a new filename.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new EncoderException("Access denied while writing video.");
        }
        finally
        {
            try { File.Delete(stage); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new EncoderException("Unable to remove temporary video.");
            }
        }
    }

    private async Task RunAsync(VideoSpec video, FrameSource source, int bytes, string stage, CancellationToken token)
    {
        var start = new ProcessStartInfo(_executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardError = true, RedirectStandardOutput = true
        };
        string size = FormattableString.Invariant($"{video.Size.Width}x{video.Size.Height}");
        string rate = FormattableString.Invariant($"{video.RateNumerator}/{video.RateDenominator}");
        foreach (string argument in new[] {
            "-nostdin", "-hide_banner", "-loglevel", "error", "-n", "-xerror",
            "-f", "rawvideo", "-pixel_format", "bgra", "-video_size", size, "-framerate", rate,
            "-i", "pipe:0", "-map_metadata", "-1", "-map_chapters", "-1",
            "-an", "-vf", SdrFilter, "-c:v", "libx264", "-pix_fmt", "yuv420p",
            "-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709" })
            start.ArgumentList.Add(argument);
        if (video.Control is { } control)
        {
            bool quality = control.Mode == RateMode.Quality;
            start.ArgumentList.Add(quality ? "-crf" : "-b:v");
            start.ArgumentList.Add(control.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                (quality ? "" : "M"));
        }
        foreach (string argument in new[] { "-progress", "pipe:1", "-f", "mp4", stage })
            start.ArgumentList.Add(argument);
        start.Environment.Remove("FFREPORT");
        _configureTestProcess?.Invoke(start);
        token.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception) { throw new EncoderException("Cannot start FFmpeg. Check the selected executable."); }

        // Never log raw messages. They can include filenames and coordinates.
        using var diagnostics = process.StandardError;
        using var output = process.StandardOutput;
        using var input = process.StandardInput.BaseStream;
        Task errors = diagnostics.BaseStream.CopyToAsync(Stream.Null);
        Task<int> progress = ReadFrameCountAsync(output);
        using var registration = token.Register(() =>
        {
            try { Stop(process); }
            catch (Exception error) when (error is Win32Exception or AggregateException)
            {
                // A tree walk can race process exit. Retry cleanup in finally.
                try { if (!process.HasExited) process.Kill(); }
                catch (Exception retry) when (retry is InvalidOperationException or Win32Exception) { }
            }
        });
        try
        {
            try
            {
                for (int index = 0; index < video.FrameCount; index++)
                {
                    token.ThrowIfCancellationRequested();
                    if (process.HasExited)
                    {
                        token.ThrowIfCancellationRequested();
                        throw new EncoderException($"FFmpeg stopped early (exit {process.ExitCode}).");
                    }
                    ReadOnlyMemory<byte> frame;
                    try { frame = await source(index, token).ConfigureAwait(false); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        throw new EncoderException($"Unable to read frame {index}.");
                    }
                    if (frame.Length != bytes)
                        throw new ArgumentException("Incorrect BGRA frame length.");
                    await input.WriteAsync(frame, token).ConfigureAwait(false);
                }
                await input.DisposeAsync().ConfigureAwait(false);
            }
            catch (IOException e) when (e is not EncoderException)
            {
                token.ThrowIfCancellationRequested();
                throw new EncoderException(process.HasExited
                    ? $"FFmpeg stopped early (exit {process.ExitCode})." : "FFmpeg stopped accepting frames.");
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new EncoderException($"FFmpeg failed (exit {process.ExitCode}).");
            if (await progress.ConfigureAwait(false) != video.FrameCount)
                throw new EncoderException("FFmpeg did not encode all requested frames.");
        }
        finally
        {
            Stop(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(errors, progress).ConfigureAwait(false);
        }
    }

    private static async Task<int> ReadFrameCountAsync(StreamReader reader)
    {
        int count = -1;
        while (await reader.ReadLineAsync().ConfigureAwait(false) is string line)
        {
            if (line.StartsWith("frame=", StringComparison.Ordinal) && int.TryParse(line.AsSpan(6), out int frame))
                count = frame;
        }
        return count;
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // Exited between the check and Kill.
        catch (Win32Exception) when (process.HasExited) { }
    }
}

public sealed class EncoderException(string message) : IOException(message);
