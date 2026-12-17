using System;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

// Distance selects a fraction of a recorded leg. Apply that fraction in the
// same map coordinates used by the renderer so the marker follows the stroke.
public readonly record struct RoutePosition(RouteLeg Leg, double Fraction, double DistanceMetres)
{
    public MapPoint Project(ProjectProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        var from = projection.Project(Leg.From);
        var to = projection.Project(Leg.To);
        if (Fraction == 0) return from;
        if (Fraction == 1) return to;
        return new MapPoint(from.Easting + Fraction * (to.Easting - from.Easting),
            from.Northing + Fraction * (to.Northing - from.Northing));
    }
}
