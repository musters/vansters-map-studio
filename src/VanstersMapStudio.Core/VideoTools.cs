using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public sealed record VideoToolStatus(string? Version, string? Problem)
{
    public bool Available => Version != null && Problem == null;
}

public sealed record VideoTools(VideoToolStatus FFmpeg, VideoToolStatus FFprobe)
{
    public bool CanEncodeH264 => FFmpeg.Available;
    public bool CanInspectVideo => FFprobe.Available;
}

public interface IVideoToolProbe
{
    // Only local user preferences or the explicit Settings draft may supply these paths.
    Task<VideoTools> CheckAsync(string ffmpegPath, string ffprobePath, CancellationToken token);
}
