using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Export;

public sealed class VideoToolProbe : IVideoToolProbe
{
    private const int MaxOutputChars = 128 * 1024;
    private const int MaxVersionLength = 80;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);
    private readonly Action<ProcessStartInfo>? _configureTestProcess;

    public VideoToolProbe() { }

    internal VideoToolProbe(Action<ProcessStartInfo> configure, TimeSpan timeout)
    {
        _configureTestProcess = configure;
        _timeout = timeout;
    }

    public async Task<VideoTools> CheckAsync(string ffmpegPath, string ffprobePath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(ffmpegPath) && string.IsNullOrWhiteSpace(ffprobePath))
            return new(Missing("ffmpeg"), Missing("ffprobe"));

        // File checks and process startup can block even before the first pipe read.
        var encoder = Task.Run(() => CheckToolAsync(ffmpegPath, "ffmpeg", token), token);
        var inspector = Task.Run(() => CheckToolAsync(ffprobePath, "ffprobe", token), token);
        await Task.WhenAll(encoder, inspector).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return new(await encoder.ConfigureAwait(false), await inspector.ConfigureAwait(false));
    }

    private static VideoToolStatus Missing(string name) =>
        new(null, $"Select {name}.exe to enable video {(name == "ffmpeg" ? "encoding" : "inspection")}.");

    private async Task<VideoToolStatus> CheckToolAsync(string path, string name, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Missing(name);
        if (!AppSettings.IsToolPath(path))
            return new(null, $"Choose a full local path to {name}.exe.");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(_timeout);
        try
        {
            if (new DriveInfo(path[..1]).DriveType == DriveType.Network || !File.Exists(path))
                return new(null, $"File unavailable. Browse to a local copy of {name}.exe.");

            string banner = await RunAsync(path, "-version", limit.Token).ConfigureAwait(false);
            var fields = banner.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || fields[0] != name || fields[1] != "version" ||
                fields[2].Length > MaxVersionLength || !fields[2].Any(char.IsAsciiDigit) ||
                fields[2].Any(c => !char.IsAsciiLetterOrDigit(c) && !"._+-".Contains(c)))
                return new(null, $"Unexpected version response. Select a compatible {name}.exe.");

            if (name == "ffmpeg")
            {
                string list = await RunAsync(path, "-encoders", limit.Token).ConfigureAwait(false);
                if (!list.Split('\n').Any(IsCpuH264))
                    return new(fields[2], "Choose an FFmpeg build with the libx264 CPU encoder.");
            }
            return new(fields[2], null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or Win32Exception
            or InvalidDataException or InvalidOperationException or ArgumentException or AggregateException)
        {
            token.ThrowIfCancellationRequested();
            // Killing a timed-out tool can close the pipe before the read observes cancellation.
            if (limit.IsCancellationRequested)
                return new(null, $"Check timed out. Check {name}.exe or select another build.");
            return new(null, $"Check failed. Verify permissions or select a working {name}.exe.");
        }
    }

    private static bool IsCpuH264(string line)
    {
        var fields = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        return fields.Length >= 2 && fields[0].StartsWith('V') && fields[1] == "libx264";
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { } // Exited during cleanup.
        catch (Win32Exception) when (process.HasExited) { }
    }

    private async Task<string> RunAsync(string path, string argument, CancellationToken token)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-hide_banner", argument }
        };
        start.Environment.Remove("FFREPORT");
        _configureTestProcess?.Invoke(start);
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        // Windows pipe reads may remain blocked until the writer exits.
        using var registration = token.Register(() =>
        {
            try { Stop(process); }
            catch (Exception error) when (error is Win32Exception or AggregateException)
            {
                // Retry during cleanup. Never throw on the timer or dispatcher thread.
            }
        });
        using var output = process.StandardOutput;
        using var errors = process.StandardError;
        var drain = errors.BaseStream.CopyToAsync(Stream.Null, token);
        try
        {
            process.StandardInput.Close();
            var result = new StringBuilder();
            var buffer = new char[4096];
            int count;
            while ((count = await output.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
            {
                if (result.Length + count > MaxOutputChars)
                    throw new InvalidDataException();
                result.Append(buffer, 0, count);
            }
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidDataException();
            return result.ToString();
        }
        finally
        {
            Stop(process);
            await process.WaitForExitAsync().ConfigureAwait(false);
            await drain.ConfigureAwait(false);
        }
    }
}
