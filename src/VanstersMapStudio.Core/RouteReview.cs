using System;
using System.Collections.Immutable;
using System.Threading;

namespace VanstersMapStudio.Core;

// GPX locations are one-based and segment numbering restarts for each track.
public sealed record SegmentLocation(int Track, int Segment);
public sealed record JumpLocation(SegmentLocation Location, int EndPoint);

public sealed record SampleLocation(int Track, int Segment, int Point);

public sealed record TimestampReview(int SampleCount, int MissingCount, SampleLocation? FirstMissing,
    SampleLocation? FirstEqual, SampleLocation? FirstBackward)
{
    public bool CanUseTime => SampleCount >= 2 && MissingCount == 0 && FirstEqual == null && FirstBackward == null;
}

// Bound diagnostic storage even if every pair of points looks suspicious.
public sealed record RouteReview(int EmptySegments, SegmentLocation? FirstEmpty,
    int SuspiciousJumps, JumpLocation? FirstJump, int RepeatedPositions, TimestampReview Timestamps)
{
    private const double LongStepMetres = 1_000;
    private const double MinimumTimedStepMetres = 100;
    private const double MaximumMetresPerSecond = 60;

    public static RouteReview Inspect(ImmutableArray<RecordedSegment> segments, RouteDistances distances, CancellationToken token)
    {
        int empty = 0, jumps = 0, repeated = 0, previousTrack = -1, segmentNumber = 0;
        SegmentLocation? firstEmpty = null;
        JumpLocation? firstJump = null;
        int sampleCount = 0, missing = 0;
        SampleLocation? firstMissing = null, firstEqual = null, firstBackward = null;
        DateTimeOffset? previousTime = null;
        for (int index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var metres = distances.CumulativeMetres[index];
            token.ThrowIfCancellationRequested();
            int track = segment.TrackIndex;
            segmentNumber = segment.SourceNumber > 0 ? segment.SourceNumber : track == previousTrack ? segmentNumber + 1 : 1;
            previousTrack = track;
            if (segment.Samples.IsEmpty)
            {
                empty++;
                firstEmpty ??= new SegmentLocation(track + 1, segmentNumber);
            }
            sampleCount += segment.Samples.Length;
            for (int i = 0; i < segment.Samples.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                // A recording has one timeline. Compare successive known instants
                // even across missing values, segment breaks and track boundaries.
                if (segment.Samples[i].TimeUtc is { } time)
                {
                    if (time == previousTime)
                        firstEqual ??= new SampleLocation(track + 1, segmentNumber, i + 1);
                    else if (time < previousTime)
                        firstBackward ??= new SampleLocation(track + 1, segmentNumber, i + 1);
                    previousTime = time;
                }
                else
                {
                    missing++;
                    firstMissing ??= new SampleLocation(track + 1, segmentNumber, i + 1);
                }

                if (i == 0) continue;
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
        var timestamps = new TimestampReview(sampleCount, missing, firstMissing, firstEqual, firstBackward);
        return new RouteReview(empty, firstEmpty, jumps, firstJump, repeated, timestamps);
    }

    private static bool IsSuspicious(RecordedSample from, RecordedSample to, double metres)
    {
        if (metres > LongStepMetres) return true;
        if (metres <= MinimumTimedStepMetres || from.TimeUtc is not { } start || to.TimeUtc is not { } end)
            return false;
        return end > start && metres > MaximumMetresPerSecond * (end - start).TotalSeconds;
    }
}
