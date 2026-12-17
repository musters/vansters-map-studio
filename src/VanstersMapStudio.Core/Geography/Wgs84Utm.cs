using System;

namespace VanstersMapStudio.Core.Geography;

// Geographic axes are longitude, latitude in degrees. Projected axes are in metres.
[method: System.Text.Json.Serialization.JsonConstructor]
public readonly record struct Wgs84Point(double Longitude, double Latitude);
public readonly record struct MapPoint(double Easting, double Northing);

public enum Hemisphere { North, South }

public interface ICoordinateTransform
{
    int SourceEpsg { get; }
    int TargetEpsg { get; }
    MapPoint Project(Wgs84Point point);
    Wgs84Point Unproject(MapPoint point);
}

// EPSG method 9807, fourth-order Krüger series specialized to the UTM equatorial origin.
public sealed class Wgs84Utm : ICoordinateTransform
{
    private const double Radians = Math.PI / 180;
    private const double SemiMajorAxis = Wgs84Geodesic.SemiMajorAxis;
    private const double Flattening = Wgs84Geodesic.Flattening;
    private const double CentralScale = 0.9996;
    private const double FalseEasting = 500_000;
    private const double SouthernOffset = 10_000_000;
    internal const int ZoneDegrees = 6;
    private const int HalfZone = ZoneDegrees / 2;
    private const int NorthEpsgBase = 32600;
    private const int SouthEpsgBase = 32700;
    private const double InverseEdgeSlackDegrees = 0.0000002;
    private static readonly double Eccentricity = Math.Sqrt(Flattening * (2 - Flattening));

    // Third flattening and the scaled rectifying radius.
    private const double N = Flattening / (2 - Flattening);
    private const double N2 = N * N, N3 = N2 * N, N4 = N3 * N;
    private const double Scale = CentralScale * SemiMajorAxis / (1 + N) * (1 + N2 / 4 + N4 / 64);

    private static ReadOnlySpan<double> Forward =>
    [
        N / 2 - 2 * N2 / 3 + 5 * N3 / 16 + 41 * N4 / 180,
        13 * N2 / 48 - 3 * N3 / 5 + 557 * N4 / 1440,
        61 * N3 / 240 - 103 * N4 / 140,
        49561 * N4 / 161280
    ];

    private static ReadOnlySpan<double> Reverse =>
    [
        N / 2 - 2 * N2 / 3 + 37 * N3 / 96 - N4 / 360,
        N2 / 48 + N3 / 15 - 437 * N4 / 1440,
        17 * N3 / 480 - 37 * N4 / 840,
        4397 * N4 / 161280
    ];

    public int SourceEpsg => 4326;
    public int TargetEpsg => (Side == Hemisphere.North ? NorthEpsgBase : SouthEpsgBase) + Zone;
    public int Zone { get; }
    public Hemisphere Side { get; }
    private double Meridian => ZoneDegrees * Zone - 180 - HalfZone;
    private double Origin => Side == Hemisphere.North ? 0 : SouthernOffset;
    private double MinLatitude => Side == Hemisphere.North ? 0 : -80;
    private double MaxLatitude => Side == Hemisphere.North ? 84 : 0;

    public Wgs84Utm(int zone, Hemisphere hemisphere)
    {
        if (zone is < 1 or > 60)
            throw new ArgumentOutOfRangeException(nameof(zone), "UTM zones range from 1 to 60.");
        if (!Enum.IsDefined(hemisphere))
            throw new ArgumentOutOfRangeException(nameof(hemisphere));
        Zone = zone;
        Side = hemisphere;
    }

    public MapPoint Project(Wgs84Point point)
    {
        Validate(point, 0);
        double latitude = point.Latitude * Radians;
        double delta = (point.Longitude - Meridian) * Radians;
        double q = Math.Asinh(Math.Tan(latitude)) - Eccentricity * Math.Atanh(Eccentricity * Math.Sin(latitude));
        double xi = Math.Atan2(Math.Sinh(q), Math.Cos(delta));
        double eta = Math.Atanh(Math.Sin(delta) / Math.Cosh(q));
        var correction = Series(xi, eta, Forward);
        return new(FalseEasting + Scale * (eta + correction.East), Origin + Scale * (xi + correction.North));
    }

    public Wgs84Point Unproject(MapPoint point)
    {
        // Reject implausible coordinates before hyperbolic functions can overflow.
        if (!double.IsFinite(point.Easting) || !double.IsFinite(point.Northing) ||
            point.Easting is < 0 or > 2 * FalseEasting || point.Northing is < 0 or > SouthernOffset)
            throw new ArgumentOutOfRangeException(nameof(point), "Check UTM easting and northing in metres.");

        double xi = (point.Northing - Origin) / Scale;
        double eta = (point.Easting - FalseEasting) / Scale;
        var correction = Series(xi, eta, Reverse);
        xi -= correction.North;
        eta -= correction.East;

        double longitude = Meridian + Math.Atan2(Math.Sinh(eta), Math.Cos(xi)) / Radians;
        double q = Math.Atanh(Math.Sin(xi) / Math.Cosh(eta));
        double latitude = RecoverLatitude(q) / Radians;
        // Published control points may be rounded to centimetres at a zone boundary.
        Validate(new(longitude, latitude), InverseEdgeSlackDegrees);
        return new(Math.Clamp(longitude, Meridian - HalfZone, Meridian + HalfZone),
            Math.Clamp(latitude, MinLatitude, MaxLatitude));
    }

    private void Validate(Wgs84Point point, double slack)
    {
        if (!double.IsFinite(point.Longitude) || !double.IsFinite(point.Latitude) ||
            Math.Abs(point.Longitude - Meridian) > HalfZone + slack ||
            point.Latitude < MinLatitude - slack || point.Latitude > MaxLatitude + slack)
            throw new ArgumentOutOfRangeException(nameof(point),
                $"Check longitude, latitude and UTM zone {Zone} {Side}. Use a single local zone within 80°S to 84°N.");
    }

    private static (double North, double East) Series(double xi, double eta, ReadOnlySpan<double> coefficients)
    {
        double north = 0, east = 0;
        for (int i = 0; i < coefficients.Length; i++)
        {
            int order = 2 * (i + 1);
            var (sin, cos) = Math.SinCos(order * xi);
            north += coefficients[i] * sin * Math.Cosh(order * eta);
            east += coefficients[i] * cos * Math.Sinh(order * eta);
        }
        return (north, east);
    }

    private static double RecoverLatitude(double q)
    {
        const int maxIterations = 12;
        const double convergence = 1e-14;
        double current = q;
        for (int i = 0; i < maxIterations; i++)
        {
            double next = q + Eccentricity * Math.Atanh(Eccentricity * Math.Tanh(current));
            if (Math.Abs(next - current) <= convergence)
                return Math.Atan(Math.Sinh(next));
            current = next;
        }
        throw new ArgumentOutOfRangeException(nameof(q), "Cannot recover latitude. Check the projected coordinates.");
    }
}
