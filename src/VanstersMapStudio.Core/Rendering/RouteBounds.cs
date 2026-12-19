using System;
using System.Collections.Generic;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

// Projected extents can be reused when a viewport changes size or padding.
public sealed class RouteBounds
{
    internal const double DefaultPaddingFraction = 0.05;
    private const double SingleLocationSpanMetres = 100;

    public ProjectProjection Projection { get; }
    public MapPoint SouthWest { get; }
    public MapPoint NorthEast { get; }

    private RouteBounds(ProjectProjection projection, MapPoint southWest, MapPoint northEast)
    {
        Projection = projection;
        SouthWest = southWest;
        NorthEast = northEast;
    }

    internal static RouteBounds? Calculate(ProjectGrid? grid, IEnumerable<Wgs84Point> points, CancellationToken token)
    {
        // Without a saved grid, find the geographic extent first. Re-enumerate
        // the immutable selection instead of allocating a flattened point array.
        if (grid == null)
        {
            double west = double.PositiveInfinity, east = double.NegativeInfinity;
            double south = double.PositiveInfinity, north = double.NegativeInfinity;
            foreach (var point in points)
            {
                west = Math.Min(west, point.Longitude);
                east = Math.Max(east, point.Longitude);
                south = Math.Min(south, point.Latitude);
                north = Math.Max(north, point.Latitude);
            }
            if (west > east) return null;
            grid = ProjectProjection.SelectGrid([new(west, south), new(east, north)], token);
        }

        // UTM is nonlinear. Project each selected vertex, including interior extrema.
        var projection = new ProjectProjection(grid);
        double left = double.PositiveInfinity, right = double.NegativeInfinity;
        double bottom = double.PositiveInfinity, top = double.NegativeInfinity;
        foreach (var point in points)
        {
            var projected = projection.Project(point);
            left = Math.Min(left, projected.Easting);
            right = Math.Max(right, projected.Easting);
            bottom = Math.Min(bottom, projected.Northing);
            top = Math.Max(top, projected.Northing);
        }
        return left > right ? null : new RouteBounds(projection, new(left, bottom), new(right, top));
    }

    public FrameCamera Fit(FrameSize size, double? paddingPixels = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        int shorterSide = Math.Min(size.Width, size.Height);
        double padding = paddingPixels ?? shorterSide * DefaultPaddingFraction;
        if (!double.IsFinite(padding) || padding < 0 || padding * 2 >= shorterSide)
            throw new ArgumentOutOfRangeException(nameof(paddingPixels), "Padding must leave a positive area for the map.");

        double width = NorthEast.Easting - SouthWest.Easting;
        double height = NorthEast.Northing - SouthWest.Northing;
        var center = new MapPoint(SouthWest.Easting + width / 2, SouthWest.Northing + height / 2);
        // For a tiny extent the representable midpoint can round toward one edge.
        // Size the camera for the more distant edge on each axis.
        double halfWidth = Math.Max(center.Easting - SouthWest.Easting, NorthEast.Easting - center.Easting);
        double halfHeight = Math.Max(center.Northing - SouthWest.Northing, NorthEast.Northing - center.Northing);
        double scale = width == 0 && height == 0
            ? SingleLocationSpanMetres / (shorterSide - 2 * padding)
            : Math.Max(halfWidth / (size.Width / 2d - padding), halfHeight / (size.Height / 2d - padding));
        return new FrameCamera(center, scale);
    }
}
