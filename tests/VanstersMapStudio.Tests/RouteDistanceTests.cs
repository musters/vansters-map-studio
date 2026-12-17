using System;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;

namespace VanstersMapStudio.Tests;

public sealed class RouteDistanceTests(ITestOutputHelper output)
{
    [Fact]
    public void ReferencePairsMeetCentimetreToleranceInBothDirections()
    {
        double worst = 0;
        string location = "";
        foreach (var pair in ReferenceData.Distances)
        {
            Wgs84Point a = new(pair.Lon1, pair.Lat1), b = new(pair.Lon2, pair.Lat2);
            foreach (var (from, to) in new[] { (a, b), (b, a) })
            {
                double distance = Wgs84Geodesic.DistanceMetres(from, to);
                var error = Math.Abs(pair.Metres - distance);
                output.WriteLine($"{from} to {to}: {distance:R} m, error {error:R} m");
                Assert.True(double.IsFinite(distance));
                if (error > worst)
                {
                    worst = error;
                    location = $"{from} to {to}";
                }
            }
        }
        Assert.True(worst <= Accuracy.DistanceMetres, $"Worst error {worst:R} m at {location}");
    }

    [Fact]
    public void AntimeridianPolesAndAntipodesUseTheShortSurfacePath()
    {
        Assert.Equal(0, Wgs84Geodesic.DistanceMetres(new(180, 40), new(-180, 40)));
        Assert.Equal(0, Wgs84Geodesic.DistanceMetres(new(-71, 90), new(81, 90)));
        Assert.Equal(0, Wgs84Geodesic.DistanceMetres(new(-81, 47), new(-81, 47)));
        Assert.Equal(1113.194908, Wgs84Geodesic.DistanceMetres(new(179.995, 0), new(-179.995, 0)), 5);
        const double halfMeridian = 20_003_931.458625;
        Assert.Equal(halfMeridian, Wgs84Geodesic.DistanceMetres(new(0, -90), new(0, 90)), 3);
        Assert.Equal(halfMeridian, Wgs84Geodesic.DistanceMetres(new(0, -35), new(180, 35)), 3);
        Assert.Equal(20_003_008.421509, Wgs84Geodesic.DistanceMetres(new(0, 0), new(179.9, 0)), 3);
        Assert.InRange(Wgs84Geodesic.DistanceMetres(new(0, 0), new(179.999999, 0.000001)),
            halfMeridian - 0.12, halfMeridian);
    }

    [Fact]
    public void CumulativeValuesRetainIndicesAcrossDuplicatesAndBreaks()
    {
        Wgs84Point a = new(0, 0), b = new(0.01, 0), c = new(45, 0), d = new(45.01, 0);
        var result = RouteDistances.Measure([[], [a, a, b, b], [], [a], [c, d], []]);
        var values = result.CumulativeMetres;
        Assert.Equal(6, values.Length);
        Assert.Empty(values[0]);
        Assert.Equal(0, values[1][0]);
        Assert.Equal(0, values[1][1]);
        Assert.Equal(1113.194908, values[1][2], 5);
        Assert.Equal(values[1][2], values[1][3]);
        Assert.Empty(values[2]);
        Assert.Equal(values[1][3], Assert.Single(values[3]));
        Assert.Equal(values[1][3], values[4][0]);
        Assert.Equal(values[4][1], result.TotalMetres);
        Assert.Equal(2226.389816, result.TotalMetres, 5);
        Assert.Empty(values[5]);
        Assert.Equal(0, RouteDistances.Measure([[], [a], [b, b]]).TotalMetres);
        Assert.Equal(0, RouteDistances.Measure([]).TotalMetres);
    }

    [Fact]
    public void RejectsInvalidInputAndHonoursCancellation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Wgs84Geodesic.DistanceMetres(new(double.NaN, 0), default));
        Assert.Throws<ArgumentOutOfRangeException>(() => Wgs84Geodesic.DistanceMetres(default, new(0, 91)));
        Assert.Throws<OperationCanceledException>(() => RouteDistances.Measure([], new CancellationToken(true)));
    }
}
