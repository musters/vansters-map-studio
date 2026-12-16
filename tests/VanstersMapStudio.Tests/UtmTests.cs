using System;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public class UtmTests
{
    [Fact]
    public void ForwardMatchesPublishedMetres()
    {
        foreach (var control in ReferenceData.Projections)
        {
            ICoordinateTransform transform = new Wgs84Utm(control.Zone,
                control.South ? Hemisphere.South : Hemisphere.North);
            var actual = transform.Project(new(control.Longitude, control.Latitude));
            Assert.True(Accuracy.Within(control.Easting, actual.Easting, Accuracy.ProjectionMetres));
            Assert.True(Accuracy.Within(control.Northing, actual.Northing, Accuracy.ProjectionMetres));
        }
    }

    [Fact]
    public void InverseUsesIndependentReferenceMetres()
    {
        foreach (var control in ReferenceData.Projections)
        {
            ICoordinateTransform transform = new Wgs84Utm(control.Zone,
                control.South ? Hemisphere.South : Hemisphere.North);
            var actual = transform.Unproject(new(control.Easting, control.Northing));
            Assert.True(Accuracy.Within(control.Longitude, actual.Longitude, Accuracy.InverseDegrees));
            Assert.True(Accuracy.Within(control.Latitude, actual.Latitude, Accuracy.InverseDegrees));
        }
    }

    [Fact]
    public void EquatorUsesExplicitHemisphereAndAxisOrder()
    {
        var north = new Wgs84Utm(17, Hemisphere.North);
        var south = new Wgs84Utm(17, Hemisphere.South);
        Assert.Equal(4326, north.SourceEpsg);
        Assert.Equal(32617, north.TargetEpsg);
        Assert.Equal(32717, south.TargetEpsg);
        Assert.Equal(new MapPoint(500000, 0), north.Project(new(-81, 0)));
        Assert.Equal(new MapPoint(500000, 10000000), south.Project(new(-81, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => north.Project(new(47, -81)));
    }

    [Fact]
    public void AllZonesRoundTripAtMeridiansAndEdges()
    {
        for (int zone = 1; zone <= 60; zone++)
        foreach (var latitude in new[] { -80d, -42, -0.001, 0, 47, 84 })
        foreach (var offset in new[] { -3d, -1.25, 0, 2.75, 3 })
        {
            var grid = new Wgs84Utm(zone, latitude < 0 ? Hemisphere.South : Hemisphere.North);
            var input = new Wgs84Point(-177 + (zone - 1) * 6 + offset, latitude);
            var result = grid.Unproject(grid.Project(input));
            Assert.True(Accuracy.Within(input.Longitude, result.Longitude, Accuracy.InverseDegrees));
            Assert.True(Accuracy.Within(input.Latitude, result.Latitude, Accuracy.InverseDegrees));
        }
    }

    [Fact]
    public void InvalidGridDefinitionsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Wgs84Utm(0, Hemisphere.North));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Wgs84Utm(61, Hemisphere.South));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Wgs84Utm(17, (Hemisphere)42));
    }

    [Theory]
    [InlineData(-81, -1)]
    [InlineData(-81, 84.001)]
    [InlineData(-77.99, 47)]
    [InlineData(-84.01, 47)]
    [InlineData(double.NaN, 47)]
    [InlineData(-81, double.PositiveInfinity)]
    public void RejectsUnsupportedGeography(double longitude, double latitude)
    {
        var grid = new Wgs84Utm(17, Hemisphere.North);
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Project(new(longitude, latitude)));
    }

    [Theory]
    [InlineData(0, 5000000)]
    [InlineData(500000, 9900000)]
    [InlineData(500000, -1)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(500000, double.NaN)]
    public void RejectsInvalidGridPoints(double east, double north)
    {
        var grid = new Wgs84Utm(17, Hemisphere.North);
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Unproject(new(east, north)));
    }
}
