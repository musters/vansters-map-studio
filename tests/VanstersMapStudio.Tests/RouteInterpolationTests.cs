using System;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class RouteInterpolationTests
{
    private static readonly ProjectProjection Projection = new(new ProjectGrid(18, Hemisphere.North));
    private static readonly Wgs84Point A = new(-75, 46);
    private static readonly Wgs84Point B = new(-75.001, 46.001);
    private static readonly Wgs84Point C = new(-75.01, 46.02);
    private static readonly Wgs84Point D = new(-75.02, 46.03);

    [Fact]
    public void ClampsAtMovingEndpointsAndInterpolatesUsingDistanceWithinTheLeg()
    {
        var route = RouteDistances.Measure([[], [D], [A, A, B, B, C, C], [D, D]]);
        var first = route.PositionAt(-100)!.Value;
        var last = route.PositionAt(double.MaxValue)!.Value;
        Assert.Equal(first, route.PositionAt(0));
        Assert.Equal(last, route.PositionAt(route.TotalMetres));
        Assert.Equal(0, first.DistanceMetres);
        Assert.Equal(route.TotalMetres, last.DistanceMetres);
        Assert.Equal(new RouteLeg(2, 1, A, B), first.Leg);
        Assert.Equal(new RouteLeg(2, 3, B, C), last.Leg);
        Assert.Equal(Projection.Project(A), first.Project(Projection));
        Assert.Equal(Projection.Project(C), last.Project(Projection));

        var atB = route.CumulativeMetres[2][2];
        var exact = route.PositionAt(atB)!.Value;
        Assert.Equal(first.Leg, exact.Leg);
        Assert.Equal(1, exact.Fraction);
        Assert.Equal(Projection.Project(B), exact.Project(Projection));
        var quarter = route.PositionAt(atB + (route.TotalMetres - atB) / 4)!.Value;
        Assert.Equal(last.Leg, quarter.Leg);
        Assert.Equal(0.25, quarter.Fraction, 12);
        MapPoint b = Projection.Project(B), c = Projection.Project(C);
        MapPoint marker = quarter.Project(Projection);
        Assert.Equal((3 * b.Easting + c.Easting) / 4, marker.Easting, 7);
        Assert.Equal((3 * b.Northing + c.Northing) / 4, marker.Northing, 7);
    }

    [Fact]
    public void ExactTieUsesArrivalAndTheNextRepresentableDistanceSkipsTheGap()
    {
        var route = RouteDistances.Measure([[A, B, B], [], [A], [D, D], [C, C, D]]);
        double boundary = route.CumulativeMetres[0][1];
        var arrival = route.PositionAt(boundary)!.Value;
        Assert.Equal(new RouteLeg(0, 0, A, B), arrival.Leg);
        Assert.Equal(Projection.Project(B), arrival.Project(Projection));
        Assert.Equal(arrival.Leg, route.PositionAt(Math.BitDecrement(boundary))!.Value.Leg);
        var departure = route.PositionAt(Math.BitIncrement(boundary))!.Value;
        Assert.Equal(new RouteLeg(4, 1, C, D), departure.Leg);
        Assert.True(departure.Fraction > 0 && departure.Fraction < 1);
        Assert.Equal(Projection.Project(C), departure.Project(Projection));
    }

    [Fact]
    public void EmptyAndStationaryRoutesHaveNoMarkerTravel()
    {
        foreach (var route in new[] { RouteDistances.Measure([]), RouteDistances.Measure([[], [A], [B, B], [C]]) })
        {
            Assert.False(route.HasTravel);
            Assert.Null(route.PositionAt(0));
            Assert.Null(route.PositionAt(100));
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void RejectsNonfiniteDistances(double metres)
    {
        var route = RouteDistances.Measure([[A, B]]);
        Assert.Throws<ArgumentOutOfRangeException>(() => route.PositionAt(metres));
    }

    [Theory]
    [InlineData(Hemisphere.North, 0)]
    [InlineData(Hemisphere.South, 10000000)]
    public void EquatorialGapPreservesTheSelectedGridOnBothSides(Hemisphere hemisphere, int northing)
    {
        var grid = new ProjectProjection(new ProjectGrid(18, hemisphere));
        var route = RouteDistances.Measure([
            [new(-75.001, 0), new(-75, 0)], [],
            [new(-74.99, 0), new(-74.989, 0)]
        ]);
        // Two 0.001 degree arcs on the WGS84 equator, excluding the gap.
        double leg = 6378137 * Math.PI / 180000;
        Assert.Equal(2 * leg, route.TotalMetres, 6);
        double boundary = route.CumulativeMetres[0][1];
        var arrival = route.PositionAt(boundary)!.Value.Project(grid);
        var departure = route.PositionAt(Math.BitIncrement(boundary))!.Value.Project(grid);
        Assert.Equal(500000d, arrival.Easting, 6);
        Assert.Equal((double)northing, arrival.Northing, 6);
        Assert.Equal((double)northing, departure.Northing, 6);
        Assert.Equal(-74.99, grid.Unproject(departure).Longitude, 8);
    }

}
