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

    public RouteGeometry(AdventureProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _segments = project.RouteSegments;
        _processing = project.Processing;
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

    public ImmutableArray<RouteStroke> CreateStrokes(ProjectProjection projection, Rgba color,
        float widthPixels, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(projection);
        token.ThrowIfCancellationRequested();
        var strokes = ImmutableArray.CreateBuilder<RouteStroke>();
        foreach (var segment in _segments)
        {
            token.ThrowIfCancellationRequested();
            if (segment.Length < 2) continue;
            var points = projection.ProjectSegment(segment.AsSpan(), token, _processing);
            if (points.Length >= 2)
                strokes.Add(new RouteStroke(points, color, widthPixels));
        }
        return strokes.ToImmutable();
    }
}
