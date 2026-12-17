using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

// Both passes share the same projected vertices. Only the active segment is clipped.
public sealed class RouteProgress
{
    internal readonly record struct Part(int Index, ImmutableArray<MapPoint> Points, ImmutableArray<int> DisplayIndices);
    private readonly ProjectProjection _projection;
    private readonly ImmutableArray<Part> _parts;

    public RouteDistances Distances { get; }
    public ImmutableArray<DrawItem> BaseStrokes { get; }

    internal RouteProgress(ProjectProjection projection, RouteDistances distances, ImmutableArray<Part> parts,
        MapTheme theme, CancellationToken token)
    {
        _projection = projection;
        Distances = distances;
        _parts = parts;
        BaseStrokes = CreateBaseStrokes(theme, token);
    }

    internal ImmutableArray<DrawItem> CreateBaseStrokes(MapTheme theme, CancellationToken token)
    {
        var strokes = ImmutableArray.CreateBuilder<DrawItem>(_parts.Length);
        foreach (var part in _parts)
        {
            token.ThrowIfCancellationRequested();
            strokes.Add(new RouteStroke(part.Points, theme.Route, theme.RouteWidthPixels, theme.RouteCap, theme.RouteJoin));
        }
        return strokes.MoveToImmutable();
    }

    public ImmutableArray<DrawItem> Travelled(double metres, MapTheme theme, CancellationToken token = default)
        => BuildForeground(metres, theme, false, token);

    public ImmutableArray<DrawItem> WithActivityMarker(double metres, MapTheme theme, CancellationToken token = default, IconImage? image = null)
        => BuildForeground(metres, theme, true, token, image);

    private ImmutableArray<DrawItem> BuildForeground(double metres, MapTheme theme, bool includeMarker, CancellationToken token, IconImage? image = null)
    {
        token.ThrowIfCancellationRequested();
        if (Distances.PositionAt(metres) is not { } position) return [];
        var endpoint = position.Project(_projection);
        var strokes = ImmutableArray.CreateBuilder<DrawItem>();
        if (position.DistanceMetres > 0)
            AddTravelled(strokes, position, endpoint, theme, token);
        if (includeMarker)
            strokes.Add(new ActivityMarker(endpoint, theme.Icon, theme.ActivitySizePixels, theme.Activity)
            {
                Image = image,
                RotationRadians = theme.OrientMarker ? Heading(position) : 0
            });
        return strokes.ToImmutable();
    }

    // Distance-based blending makes scrubbing and out-of-order frame renders deterministic.
    private double Heading(RoutePosition position)
    {
        const double maxBlendMetres = 10;
        var leg = position.Leg;
        var distances = Distances.CumulativeMetres[leg.SegmentIndex];
        double start = distances[leg.StartIndex], end = distances[leg.StartIndex + 1];
        double blend = Math.Min(maxBlendMetres, (end - start) / 2);
        double angle = Direction(leg);
        double travelled = position.DistanceMetres - start, remaining = end - position.DistanceMetres;

        // PositionAt skips repeated samples. Never borrow direction across a recording gap.
        if (start > distances[0] && travelled < blend)
        {
            var previous = Distances.PositionAt(start)!.Value.Leg;
            return angle - HalfTurn(Direction(previous), angle, travelled / blend);
        }
        if (end < distances[^1] && remaining < blend)
        {
            var next = Distances.PositionAt(Math.BitIncrement(end))!.Value.Leg;
            return angle + HalfTurn(angle, Direction(next), remaining / blend);
        }
        return angle;

        double Direction(RouteLeg segment)
        {
            var from = _projection.Project(segment.From);
            var to = _projection.Project(segment.To);
            return Math.Atan2(from.Northing - to.Northing, to.Easting - from.Easting);
        }

        // Both sides meet at the same bisector, including turns through +/- pi.
        static double HalfTurn(double from, double to, double fractionAway)
        {
            double turn = Math.IEEERemainder(to - from, Math.Tau);
            double t = 1 - fractionAway;
            return turn * 0.5 * t * t * (3 - 2 * t);
        }
    }

    private void AddTravelled(ImmutableArray<DrawItem>.Builder strokes, RoutePosition position,
        MapPoint endpoint, MapTheme theme, CancellationToken token)
    {
        foreach (var part in _parts)
        {
            token.ThrowIfCancellationRequested();
            if (part.Index > position.Leg.SegmentIndex) break;
            StrokeTip? tip = null;
            if (position.DistanceMetres < Distances.CumulativeMetres[part.Index][^1])
            {
                int start = position.Leg.StartIndex;
                int vertex = part.DisplayIndices.IsEmpty ? start : part.DisplayIndices[start];
                tip = new StrokeTip(vertex, endpoint);
            }
            strokes.Add(new RouteStroke(part.Points, theme.Progress, theme.ProgressWidthPixels,
                theme.RouteCap, theme.RouteJoin) { Tip = tip });
        }
    }
}
