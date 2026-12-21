using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

// CumulativeMetres[segment][sample] uses playback segment order and original sample indices.
public sealed class RouteDistances
{
    private readonly ImmutableArray<ImmutableArray<Wgs84Point>> _segments;
    private readonly ImmutableArray<int> _movingSegments;

    private RouteDistances(ImmutableArray<ImmutableArray<Wgs84Point>> segments,
        ImmutableArray<ImmutableArray<double>> cumulative, ImmutableArray<int> movingSegments, double total)
    {
        _segments = segments;
        _movingSegments = movingSegments;
        CumulativeMetres = cumulative;
        TotalMetres = total;
    }

    public ImmutableArray<ImmutableArray<double>> CumulativeMetres { get; }
    public double TotalMetres { get; }
    public bool HasTravel => !_movingSegments.IsEmpty;
    internal bool Matches(AdventureProject project) =>
        _segments == project.RouteSegments || ReferenceEquals(this, project.Recording?.Distances);

    public RoutePosition? PositionAt(double metres)
    {
        if (!double.IsFinite(metres)) throw new ArgumentOutOfRangeException(nameof(metres));
        if (!HasTravel) return null;
        double target = Math.Clamp(metres, 0, TotalMetres);

        // At a gap, retain the arriving leg until the requested distance increases.
        int low = 0, high = _movingSegments.Length - 1;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (CumulativeMetres[_movingSegments[mid]][^1] < target) low = mid + 1;
            else high = mid;
        }

        int index = _movingSegments[low];
        var distances = CumulativeMetres[index];
        // Select the first endpoint reaching the target. At zero skip any
        // leading duplicates so the chosen interval always has positive length.
        low = 1;
        high = distances.Length - 1;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (distances[mid] < target || distances[mid] == 0) low = mid + 1;
            else high = mid;
        }

        int start = low - 1;
        double fraction = (target - distances[start]) / (distances[low] - distances[start]);
        var segment = _segments[index];
        return new RoutePosition(new RouteLeg(index, start, segment[start], segment[low]), fraction, target);
    }

    public static RouteDistances Measure(ImmutableArray<ImmutableArray<Wgs84Point>> segments,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = ImmutableArray.CreateBuilder<ImmutableArray<double>>(segments.Length);
        var movingSegments = ImmutableArray.CreateBuilder<int>();
        double total = 0;
        for (int index = 0; index < segments.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var segment = segments[index];
            if (segment.IsEmpty)
            {
                result.Add([]);
                continue;
            }

            var samples = ImmutableArray.CreateBuilder<double>(segment.Length);
            samples.Add(total);
            foreach (var leg in RouteGeometry.SegmentLegs(segment, index, token))
            {
                total += Wgs84Geodesic.DistanceMetres(leg.From, leg.To);
                samples.Add(total);
            }
            if (total > samples[0]) movingSegments.Add(index);
            result.Add(samples.MoveToImmutable());
        }
        return new RouteDistances(segments, result.MoveToImmutable(), movingSegments.ToImmutable(), total);
    }
}
