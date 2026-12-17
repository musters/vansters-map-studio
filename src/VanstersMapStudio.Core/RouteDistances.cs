using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

// CumulativeMetres[segment][sample] retains the original GPX indexing.
public sealed record RouteDistances(ImmutableArray<ImmutableArray<double>> CumulativeMetres, double TotalMetres)
{
    public static RouteDistances Measure(ImmutableArray<ImmutableArray<Wgs84Point>> segments,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = ImmutableArray.CreateBuilder<ImmutableArray<double>>(segments.Length);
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
            result.Add(samples.MoveToImmutable());
        }
        return new RouteDistances(result.MoveToImmutable(), total);
    }
}
