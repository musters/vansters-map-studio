using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

// Indices are zero-based within the original recording, including empty segments.
public readonly record struct RouteLeg(int SegmentIndex, int StartIndex, Wgs84Point From, Wgs84Point To);

// Capture the immutable inputs once so a processing change cannot affect a frame in progress.
public sealed class RouteGeometry
{
    private readonly ImmutableArray<ImmutableArray<Wgs84Point>> _segments;
    private readonly RouteProcessingSettings _processing;
    private readonly ProjectGrid? _grid;
    private readonly RouteDistances? _distances;

    public RouteGeometry(AdventureProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _segments = project.RouteSegments;
        _processing = project.Processing;
        _grid = project.Grid;
        _distances = project.Recording?.Distances;
    }

    // Only supply landmark anchors selected for fitting. Single samples are
    // locations even when their segment cannot produce a stroke.
    public RouteBounds? GetBounds(bool routeVisible = true, ImmutableArray<Wgs84Point> landmarks = default,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return RouteBounds.Calculate(_grid, SelectedPoints(), token);

        IEnumerable<Wgs84Point> SelectedPoints()
        {
            if (routeVisible)
            {
                foreach (var segment in _segments)
                {
                    token.ThrowIfCancellationRequested();
                    foreach (var point in _processing.Display(segment, token))
                        yield return point;
                }
            }
            if (!landmarks.IsDefaultOrEmpty)
                foreach (var point in landmarks)
                {
                    token.ThrowIfCancellationRequested();
                    yield return point;
                }
        }
    }

    // Measurements always use the original sample pairs, including zero-length legs.
    public IEnumerable<RouteLeg> Legs(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        for (int segmentIndex = 0; segmentIndex < _segments.Length; segmentIndex++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var leg in SegmentLegs(_segments[segmentIndex], segmentIndex, token))
                yield return leg;
        }
    }

    internal static IEnumerable<RouteLeg> SegmentLegs(ImmutableArray<Wgs84Point> segment, int segmentIndex,
        CancellationToken token)
    {
        for (int i = 1; i < segment.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            yield return new RouteLeg(segmentIndex, i - 1, segment[i - 1], segment[i]);
        }
    }

    public RouteProgress PrepareProgress(ProjectProjection projection, MapTheme theme, CancellationToken token = default)
    {
        var distances = _distances ?? RouteDistances.Measure(_segments, token);
        var parts = ImmutableArray.CreateBuilder<RouteProgress.Part>();
        foreach (var (index, points) in ProjectSegments(projection, token))
        {
            var raw = _segments[index];
            var cumulative = distances.CumulativeMetres[index];
            if (cumulative[0] == cumulative[^1]) continue;

            // Only collapsed segments need a lookup from original sample to displayed vertex.
            ImmutableArray<int> displayIndices = [];
            if (raw.Length != points.Length)
            {
                var indices = ImmutableArray.CreateBuilder<int>(raw.Length);
                int vertex = -1;
                for (int i = 0; i < raw.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!_processing.OmitPosition(raw.AsSpan(), i)) vertex++;
                    indices.Add(vertex);
                }
                displayIndices = indices.MoveToImmutable();
            }
            parts.Add(new RouteProgress.Part(index, points, displayIndices));
        }
        return new RouteProgress(projection, distances, parts.ToImmutable(), theme, token);
    }

    public ImmutableArray<RouteStroke> CreateStrokes(ProjectProjection projection, MapTheme theme,
        CancellationToken token = default) =>
        CreateStrokes(projection, theme.Route, theme.RouteWidthPixels, token, theme.RouteCap, theme.RouteJoin);

    public ImmutableArray<RouteStroke> CreateStrokes(ProjectProjection projection, Rgba color,
        float widthPixels, CancellationToken token = default, StrokeCap cap = StrokeCap.Flat,
        StrokeJoin join = StrokeJoin.Miter)
    {
        var strokes = ImmutableArray.CreateBuilder<RouteStroke>();
        foreach (var (_, points) in ProjectSegments(projection, token))
            strokes.Add(new RouteStroke(points, color, widthPixels, cap, join));
        return strokes.ToImmutable();
    }

    private IEnumerable<(int Index, ImmutableArray<MapPoint> Points)> ProjectSegments(
        ProjectProjection projection, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(projection);
        token.ThrowIfCancellationRequested();
        for (int index = 0; index < _segments.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var segment = _segments[index];
            if (segment.Length < 2) continue;
            var points = projection.ProjectSegment(segment.AsSpan(), token, _processing);
            if (points.Length >= 2) yield return (index, points);
        }
    }
}
