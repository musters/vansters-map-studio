using System;
using System.Collections.Immutable;
using System.Threading;

namespace VanstersMapStudio.Core;

// GPX locations are one-based and segment numbering restarts for each track.
public sealed record SegmentLocation(int Track, int Segment);
public sealed record JumpLocation(SegmentLocation Location, int EndPoint);

// Bound diagnostic storage even if every pair of points looks suspicious.
public sealed record RouteReview(int EmptySegments, SegmentLocation? FirstEmpty,
    int SuspiciousJumps, JumpLocation? FirstJump, int RepeatedPositions)
{
    private const double LongStepMetres = 1_000;
    private const double MinimumTimedStepMetres = 100;
    private const double MaximumMetresPerSecond = 60;

    public static RouteReview Inspect(ImmutableArray<RecordedSegment> segments, RouteDistances distances, CancellationToken token)
    {
        int empty = 0, jumps = 0, repeated = 0, previousTrack = -1, segmentNumber = 0;
        SegmentLocation? firstEmpty = null;
        JumpLocation? firstJump = null;
        for (int index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var metres = distances.CumulativeMetres[index];
            token.ThrowIfCancellationRequested();
            int track = segment.TrackIndex;
            segmentNumber = track == previousTrack ? segmentNumber + 1 : 1;
            previousTrack = track;
            if (segment.Samples.IsEmpty)
            {
                empty++;
                firstEmpty ??= new SegmentLocation(track + 1, segmentNumber);
            }
            for (int i = 1; i < segment.Samples.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (segment.Samples[i - 1].Position == segment.Samples[i].Position)
                {
                    repeated++;
                    continue;
                }
                if (!IsSuspicious(segment.Samples[i - 1], segment.Samples[i], metres[i] - metres[i - 1])) continue;
                jumps++;
                firstJump ??= new JumpLocation(new SegmentLocation(track + 1, segmentNumber), i + 1);
            }
        }
        return new RouteReview(empty, firstEmpty, jumps, firstJump, repeated);
    }

    private static bool IsSuspicious(RecordedSample from, RecordedSample to, double metres)
    {
        if (metres > LongStepMetres) return true;
        if (metres <= MinimumTimedStepMetres || from.TimeUtc is not { } start || to.TimeUtc is not { } end)
            return false;
        return end > start && metres > MaximumMetresPerSecond * (end - start).TotalSeconds;
    }
}
