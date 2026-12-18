using System;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using System.Threading;

namespace VanstersMapStudio.Core.Geography;

// Persist only the grid identity. Recreate the validated transform when opening the project.
public sealed record ProjectGrid(
    [property: JsonRequired] int Zone,
    [property: JsonRequired, JsonConverter(typeof(JsonStringEnumConverter<Hemisphere>))] Hemisphere Hemisphere);

public sealed class ProjectProjection
{
    private readonly Wgs84Utm _transform;
    public ProjectGrid Grid { get; }
    public int TargetEpsg => _transform.TargetEpsg;

    public ProjectProjection(ProjectGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        _transform = new Wgs84Utm(grid.Zone, grid.Hemisphere);
        Grid = grid;
    }

    // Only choose a grid for a new project. A point exactly on a boundary can belong
    // to either adjacent strip, so use the entire extent instead of the first point.
    public static ProjectGrid SelectGrid(ReadOnlySpan<Wgs84Point> points, CancellationToken token = default)
    {
        if (points.IsEmpty)
            throw new ArgumentException("Select a grid explicitly or supply at least one location.", nameof(points));

        double west = 180, east = -180, south = 90, north = -90;
        foreach (var point in points)
        {
            token.ThrowIfCancellationRequested();
            ValidateGeographic(point);
            west = Math.Min(west, point.Longitude);
            east = Math.Max(east, point.Longitude);
            south = Math.Min(south, point.Latitude);
            north = Math.Max(north, point.Latitude);
        }

        if (east - west > 180)
            throw new ArgumentException("Antimeridian or global extent. Split the route into local projects.");
        if (south < 0 && north > 0)
            throw new ArgumentException("The extent crosses the equator. Use separate northern and southern projects.");

        var side = south < 0 ? Hemisphere.South : Hemisphere.North;
        // Prefer the eastern strip for a point on a shared edge. Include +180 in zone 60.
        for (int zone = 60; zone >= 1; zone--)
        {
            double left = -180 + (zone - 1) * Wgs84Utm.ZoneDegrees;
            if (west >= left && east <= left + Wgs84Utm.ZoneDegrees)
                return new ProjectGrid(zone, side);
        }
        throw new ArgumentException("The extent crosses UTM zones. Split the route into single-zone projects.");
    }

    public Wgs84Point Unproject(MapPoint point) => _transform.Unproject(point);

    public MapPoint Project(Wgs84Point point)
    {
        ValidateGeographic(point);
        return _transform.Project(point);
    }

    public ImmutableArray<MapPoint> ProjectSegment(ReadOnlySpan<Wgs84Point> points, CancellationToken token = default) =>
        ProjectSegment(points, token, RouteProcessingSettings.Original);

    internal ImmutableArray<MapPoint> ProjectSegment(ReadOnlySpan<Wgs84Point> points, CancellationToken token,
        RouteProcessingSettings processing)
    {
        token.ThrowIfCancellationRequested();
        var result = ImmutableArray.CreateBuilder<MapPoint>(points.Length);
        for (int i = 0; i < points.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i > 0 && Math.Abs(points[i].Longitude - points[i - 1].Longitude) > 180)
                throw new ArgumentException("Antimeridian crossing. Split the route into local projects.");
            if (!processing.OmitPosition(points, i))
                result.Add(Project(points[i]));
        }
        return result.Count == result.Capacity ? result.MoveToImmutable() : result.ToImmutable();
    }

    // The supplied coordinates are projected outer edges, not geographic degrees.
    public void ValidateRaster(int epsg, MapPoint topLeft, MapPoint bottomRight)
    {
        if (epsg != TargetEpsg)
            throw new ArgumentException($"Reproject the raster to EPSG:{TargetEpsg} before import.", nameof(epsg));
        if (topLeft.Easting >= bottomRight.Easting || topLeft.Northing <= bottomRight.Northing)
            throw new ArgumentException("Supply a north-up raster with a positive width and height.");

        _transform.Unproject(topLeft);
        _transform.Unproject(bottomRight);
        _transform.Unproject(new(topLeft.Easting, bottomRight.Northing));
        _transform.Unproject(new(bottomRight.Easting, topLeft.Northing));
    }

    private static void ValidateGeographic(Wgs84Point point)
    {
        if (!double.IsFinite(point.Longitude) || !double.IsFinite(point.Latitude) ||
            point.Longitude is < -180 or > 180 || point.Latitude is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(point), "Supply finite WGS84 longitude and latitude in degrees.");
        if (point.Latitude is < -80 or > 84)
            throw new ArgumentOutOfRangeException(nameof(point), "Polar extent. Use a local route between 80°S and 84°N.");
    }
}
