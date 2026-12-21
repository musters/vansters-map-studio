using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public static class SegmentOrdering
{
    public static int[] Invert(ImmutableArray<int> order, int count, CancellationToken token)
    {
        if (order.IsDefault || order.Length != count)
            throw new InvalidDataException("Expected one entry per segment.");
        var inverse = new int[count];
        Array.Fill(inverse, -1);
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int old = order[i];
            if ((uint)old >= (uint)count || inverse[old] >= 0)
                throw new InvalidDataException("Each recorded segment must appear exactly once.");
            inverse[old] = i;
        }
        return inverse;
    }

    public static RecordedGpx Reorder(this RecordedGpx recording, ImmutableArray<int> order, CancellationToken token)
    {
        Invert(order, recording.Segments.Length, token);
        return Apply(recording, order, token);
    }

    internal static RecordedGpx Apply(RecordedGpx recording, ImmutableArray<int> order, CancellationToken token)
    {
        var sources = ImmutableArray.CreateBuilder<int>(order.Length);
        bool original = true;
        foreach (int index in order)
        {
            token.ThrowIfCancellationRequested();
            int source = recording.SourceOrder.IsEmpty ? index : recording.SourceOrder[index];
            original &= source == sources.Count;
            sources.Add(source);
        }
        var geometry = order.Select(i => recording.Geometry[i]).ToImmutableArray();
        var segments = order.Select(i => recording.Segments[i]).ToImmutableArray();
        var distances = RouteDistances.Measure(geometry, token);
        return recording with
        {
            Geometry = geometry, Segments = segments, Distances = distances,
            Review = RouteReview.Inspect(segments, distances, token),
            SourceOrder = original ? [] : sources.MoveToImmutable()
        };
    }
}

public sealed partial class AdventureProject
{
    public async Task ReorderSegmentsAsync(ImmutableArray<int> order, CancellationToken token)
    {
        var before = Recording ?? throw new InvalidOperationException("Verify the recording first.");
        var landmarks = Landmarks;
        var maps = Minimaps;
        var result = await Task.Run(() =>
        {
            var inverse = SegmentOrdering.Invert(order, before.Segments.Length, token);
            var next = SegmentOrdering.Apply(before, order, token);
            RouteOccurrence Move(RouteOccurrence visit)
            {
                token.ThrowIfCancellationRequested();
                int index = inverse[visit.SegmentIndex];
                var distances = next.Distances.CumulativeMetres[index];
                double start = distances[visit.StartIndex], end = distances[visit.StartIndex + 1];
                if (end <= start) throw new InvalidDataException("A saved visit would lose its moving interval. Order unchanged.");
                double metres = visit.Fraction == 1 ? end : start + visit.Fraction * (end - start);
                return visit with { SegmentIndex = index, DistanceMetres = metres };
            }

            return (Recording: next,
                Landmarks: landmarks.Select(l => l with { Occurrence = Move(l.Occurrence) }).ToImmutableArray(),
                Maps: maps.Select(m => m.Visit == null ? m : m with { Visit = Move(m.Visit) }).ToImmutableArray());
        }, token);

        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(before, Recording) || landmarks != Landmarks || maps != Minimaps)
            throw new InvalidOperationException("The recording or its visits changed. Reopen Segment order.");
        Recording = result.Recording;
        _segments = Recording.Geometry;
        Landmarks = result.Landmarks;
        Minimaps = result.Maps;
        RecordingChanged?.Invoke(this, EventArgs.Empty);
        LandmarksChanged?.Invoke(this, EventArgs.Empty);
        MinimapsChanged?.Invoke(this, EventArgs.Empty);
    }
}
