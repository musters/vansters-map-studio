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

    internal RouteProgress(ProjectProjection projection, RouteDistances distances, ImmutableArray<Part> parts, MapTheme theme)
    {
        _projection = projection;
        Distances = distances;
        _parts = parts;
        var strokes = ImmutableArray.CreateBuilder<DrawItem>(parts.Length);
        foreach (var part in parts)
            strokes.Add(new RouteStroke(part.Points, theme.Route, theme.RouteWidthPixels, theme.RouteCap, theme.RouteJoin));
        BaseStrokes = strokes.MoveToImmutable();
    }

    public ImmutableArray<DrawItem> Travelled(double metres, MapTheme theme, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (Distances.PositionAt(metres) is not { } position || position.DistanceMetres == 0) return [];
        var strokes = ImmutableArray.CreateBuilder<DrawItem>();
        foreach (var part in _parts)
        {
            token.ThrowIfCancellationRequested();
            if (part.Index > position.Leg.SegmentIndex) break;
            StrokeTip? tip = null;
            if (position.DistanceMetres < Distances.CumulativeMetres[part.Index][^1])
            {
                int start = position.Leg.StartIndex;
                int vertex = part.DisplayIndices.IsEmpty ? start : part.DisplayIndices[start];
                tip = new StrokeTip(vertex, position.Project(_projection));
            }
            strokes.Add(new RouteStroke(part.Points, theme.Progress, theme.ProgressWidthPixels,
                theme.RouteCap, theme.RouteJoin) { Tip = tip });
        }
        return strokes.ToImmutable();
    }
}
