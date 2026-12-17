using System;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core.Rendering;

public readonly record struct VideoSpec(FrameSize Size, int FrameCount, int RateNumerator, int RateDenominator)
{
    public VideoRateControl? Control { get; init; }
}

// Supply one opaque, packed sRGB BGRA frame at a time. The source may reuse its
// buffer when the next zero-based index is requested.
public delegate ValueTask<ReadOnlyMemory<byte>> FrameSource(int index, CancellationToken token);

public interface IVideoEncoder
{
    // Create a new file only after the encoder successfully finishes.
    Task EncodeAsync(VideoSpec video, FrameSource source, string outputPath, CancellationToken token = default);
}
