using System;
using System.Collections.Immutable;

namespace VanstersMapStudio.Tests.Fixtures;

// See docs/accuracy.md for provenance, units and the scope of these acceptance limits.
internal static class Accuracy
{
    internal const double DistanceMetres = 0.01;
    internal const double ProjectionMetres = 0.02;
    internal const double InverseDegrees = 0.0000002;
    internal const double AlignmentPixels = 0.25;
    internal const int RenderChannel = 2;
    internal const int AlphaChannel = 0;
    internal const int CompositeChannel = 1;
    internal const int DecodedChannel = 4;

    internal static bool Within(double expected, double actual, double tolerance) =>
        double.IsFinite(expected) && double.IsFinite(actual) && double.IsFinite(tolerance)
        && Math.Abs(actual - expected) <= tolerance;

    // Compare corresponding rows or patches. A single bad channel must remain visible.
    internal static bool ChannelsMatch(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, int tolerance)
    {
        if (expected.IsEmpty || expected.Length != actual.Length)
            return false;

        for (int index = 0; index < expected.Length; index++)
            if (!Within(expected[index], actual[index], tolerance))
                return false;
        return true;
    }
}

internal static class ReferenceData
{
    internal readonly record struct Distance(double Lon1, double Lat1, double Lon2, double Lat2, double Metres);
    internal readonly record struct Utm(int Zone, bool South, double Longitude, double Latitude,
        double Easting, double Northing);
    internal readonly record struct RasterPoint(double Easting, double Northing, double X, double Y);

    internal static ImmutableArray<Distance> Distances { get; } =
    [
        new(-81, 0, -80.99, 0, 1113.194907932736),
        new(174.81, -41.32, -5.50, 40.96, 19959679.267)
    ];

    internal static ImmutableArray<Utm> Projections { get; } =
    [
        new(10, false, -120.108, 34.36116666, 765975.641, 3805993.134),
        new(17, false, -81, 0, 500000, 0),
        new(59, true, 174, -44, 740526.32, 5123750.87)
    ];

    internal static ImmutableArray<RasterPoint> Raster { get; } =
    [
        new(765015.641, 3806713.134, 0.5, 0.5),
        new(765975.641, 3805993.134, 480.5, 360.5),
        new(766933.641, 3805275.134, 959.5, 719.5)
    ];

    internal static ReadOnlySpan<byte> RouteRed => [230, 70, 64, 255];
    internal static ReadOnlySpan<byte> AlphaRamp => [0, 1, 128, 254, 255];
    internal static ReadOnlySpan<byte> RedOverBlack => [128, 0, 0];
    internal static ReadOnlySpan<byte> RedOverWhite => [255, 127, 127];

    internal static ReadOnlySpan<byte> ColorChart =>
    [
        0, 0, 0,       128, 128, 128, 255, 255, 255,
        255, 0, 0,     0, 255, 0,     0, 0, 255,
        230, 70, 64,   133, 133, 133
    ];
}
