using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;

namespace VanstersMapStudio;

public sealed record StillOptions(FrameSize Size, bool OpaqueWhite = false, Guid? LandmarkId = null);

public sealed record ExportRequest(OutputKind Kind, string Destination, Guid? MinimapId = null, int FrameIndex = 0,
    StillOptions? Still = null);

public sealed record ExportPrompts(Func<LicenceReview, ReviewDecision> Review,
    Func<OutputPreflight, bool> ConfirmSize,
    Func<OverwriteRequest, CancellationToken, Task<bool>> ConfirmOverwrite);

// Borrow both the stream and the straight BGRA frame until the returned operation completes.
public delegate ValueTask EncodePng(Stream output, FrameSize size, ReadOnlyMemory<byte> pixels, CancellationToken token);

public sealed class ExportCoordinator
{
    private readonly Func<AppSettings> _settings;
    private readonly EncodePng _png;
    private readonly Func<AppSettings, (FFmpegEncoder Encoder, VideoOutputValidator Validator)> _video;

    internal ExportCoordinator(Func<AppSettings> settings, EncodePng png,
        Func<AppSettings, (FFmpegEncoder, VideoOutputValidator)>? video = null)
    {
        _settings = settings;
        _png = png ?? throw new ArgumentNullException(nameof(png));
        _video = video ?? (local =>
        {
            if (string.IsNullOrEmpty(local.FFmpegPath) || string.IsNullOrEmpty(local.FFprobePath))
                throw new InvalidDataException("Select FFmpeg and ffprobe in Settings before exporting video.");
            return (new FFmpegEncoder(local.FFmpegPath), new VideoOutputValidator(local));
        });
    }

    internal string? VideoToolProblem()
    {
        var settings = _settings();
        if (string.IsNullOrWhiteSpace(settings.FFmpegPath) && string.IsNullOrWhiteSpace(settings.FFprobePath))
            return "Select FFmpeg and ffprobe in Settings, check both tools and save.";
        if (string.IsNullOrWhiteSpace(settings.FFmpegPath)) return "Select FFmpeg with libx264 in Settings and save.";
        if (string.IsNullOrWhiteSpace(settings.FFprobePath)) return "Select ffprobe in Settings and save.";
        return null;
    }

    public async Task<Publication> ExportAsync(AdventureProject project, string projectFolder,
        ExportRequest request, ExportPrompts prompts, ExportProgress progress, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(progress);
        if (!Path.IsPathFullyQualified(request.Destination) || !char.IsAsciiLetter(request.Destination[0]) ||
            request.Destination.AsSpan(2).Contains(':'))
            throw new ArgumentException("Choose a full local output path.");
        if (request.FrameIndex < 0 || (request.Kind != OutputKind.IntroPng && request.FrameIndex != 0) ||
            request.FrameIndex >= project.Output.Timing.FrameCount)
            throw new ArgumentException("Select a valid intro frame.");
        string destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.Destination));
        string folder = Path.GetDirectoryName(destination) ?? throw new ArgumentException("Choose an output name.");
        var settings = _settings();
        Publication? publication = null;
        bool accepted = await ExportSnapshot.RunAsync(project, projectFolder, new ResourceLimits(settings),
            request.MinimapId, prompts.Review, PublishAsync, token, request.Kind, folder, prompts.ConfirmSize,
            progress: progress, still: request.Still).ConfigureAwait(false);
        if (!accepted) return new(false);
        return publication is { Committed: true } ? publication :
            throw new InvalidOperationException("The export did not publish.");

        async Task PublishAsync(ExportSnapshot job, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            if (request.Kind == OutputKind.Video)
            {
                var tools = _video(settings);
                await tools.Validator.CheckToolsAsync(stop).ConfigureAwait(false);
                publication = await job.PublishAsync(destination, (path, _) => job.StreamVideoAsync(tools.Encoder, path),
                    prompts.ConfirmOverwrite, tools.Validator).ConfigureAwait(false);
                return;
            }

            publication = await job.PublishAsync(destination, WriteAsync, prompts.ConfirmOverwrite,
                stillIndex: request.FrameIndex).ConfigureAwait(false);

            async Task WriteAsync(string path, CancellationToken cancel)
            {
                if (request.Kind == OutputKind.PngSequence)
                {
                    await job.StreamPngSequenceAsync((index, frame, frameToken) =>
                        WritePngAsync(Path.Combine(path, PngOutputValidator.FrameName(index, job.Preflight.FrameCount)), job.Size,
                            frame, frameToken)).ConfigureAwait(false);
                    return;
                }
                cancel.ThrowIfCancellationRequested();
                var pixels = new byte[job.Size.ByteCount];
                job.RenderPng(request.FrameIndex, pixels);
                await WritePngAsync(path, job.Size, pixels, cancel).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask WritePngAsync(string path, FrameSize size, ReadOnlyMemory<byte> pixels, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            4096, FileOptions.Asynchronous);
        await _png(file, size, pixels, token).ConfigureAwait(false);
        await file.FlushAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
    }
}
