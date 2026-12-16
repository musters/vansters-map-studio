using System;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public class AccuracyTests
{
    [Theory]
    [InlineData(Accuracy.DistanceMetres, 0.01)]
    [InlineData(Accuracy.ProjectionMetres, 0.02)]
    [InlineData(Accuracy.InverseDegrees, 0.0000002)]
    [InlineData(Accuracy.AlignmentPixels, 0.25)]
    public void LimitsAreInclusiveAndRejectNonFiniteValues(double limit, double documentedLimit)
    {
        Assert.Equal(documentedLimit, limit);
        Assert.True(Accuracy.Within(0, -limit, limit));
        Assert.True(Accuracy.Within(0, limit, limit));
        Assert.False(Accuracy.Within(0, Math.BitIncrement(limit), limit));
        Assert.False(Accuracy.Within(0, double.NaN, limit));
        Assert.False(Accuracy.Within(double.NegativeInfinity, 0, limit));
        Assert.False(Accuracy.Within(0, 1, double.PositiveInfinity));
    }

    [Fact]
    public void ReferenceValuesDistinguishSmallAndLargeDisplacements()
    {
        foreach (var distance in ReferenceData.Distances)
            CheckDisplacement(distance.Metres, Accuracy.DistanceMetres);
        foreach (var point in ReferenceData.Projections)
        {
            CheckDisplacement(point.Easting, Accuracy.ProjectionMetres);
            CheckDisplacement(point.Northing, Accuracy.ProjectionMetres);
            CheckDisplacement(point.Longitude, Accuracy.InverseDegrees);
            CheckDisplacement(point.Latitude, Accuracy.InverseDegrees);
        }
        foreach (var point in ReferenceData.Raster)
        {
            CheckDisplacement(point.X, Accuracy.AlignmentPixels);
            CheckDisplacement(point.Y, Accuracy.AlignmentPixels);
        }
    }

    private static void CheckDisplacement(double expected, double tolerance)
    {
        Assert.True(Accuracy.Within(expected, expected + tolerance / 2, tolerance));
        Assert.False(Accuracy.Within(expected, expected - 2 * tolerance, tolerance));
    }

    [Fact]
    public void RasterCentersAgreeWithIndependentGeotransform()
    {
        const double west = 765014.641, north = 3806714.134, metresPerPixel = 2;
        foreach (var point in ReferenceData.Raster)
        {
            Assert.Equal(point.Easting, west + point.X * metresPerPixel, 6);
            Assert.Equal(point.Northing, north - point.Y * metresPerPixel, 6);
        }
        Assert.Equal(ReferenceData.Projections[0].Easting, ReferenceData.Raster[1].Easting);
        Assert.Equal(ReferenceData.Projections[0].Northing, ReferenceData.Raster[1].Northing);
    }

    [Fact]
    public void PixelChecksCatchOneBadChannelEvenAtTheEndOfAPatch()
    {
        Assert.Equal((2, 0, 1, 4), (Accuracy.RenderChannel, Accuracy.AlphaChannel,
            Accuracy.CompositeChannel, Accuracy.DecodedChannel));
        CheckChannels(ReferenceData.RouteRed, Accuracy.RenderChannel);
        CheckChannels(ReferenceData.AlphaRamp, Accuracy.AlphaChannel);
        CheckChannels(ReferenceData.RedOverBlack, Accuracy.CompositeChannel);
        CheckChannels(ReferenceData.RedOverWhite, Accuracy.CompositeChannel);
        CheckChannels(ReferenceData.ColorChart, Accuracy.DecodedChannel);
        Assert.False(Accuracy.ChannelsMatch([], [], Accuracy.RenderChannel));
    }

    private static void CheckChannels(ReadOnlySpan<byte> expected, int tolerance)
    {
        var actual = expected.ToArray();
        Assert.True(Accuracy.ChannelsMatch(expected, actual, tolerance));
        Assert.False(Accuracy.ChannelsMatch(expected, actual.AsSpan(1), tolerance));
        int direction = expected[^1] > 127 ? -1 : 1;
        actual[^1] = checked((byte)(expected[^1] + direction * tolerance));
        Assert.True(Accuracy.ChannelsMatch(expected, actual, tolerance));
        actual[^1] = checked((byte)(actual[^1] + direction));
        Assert.False(Accuracy.ChannelsMatch(expected, actual, tolerance));
    }
}
