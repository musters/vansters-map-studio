using System;

namespace VanstersMapStudio.Core.Geography;

// Vincenty inverse equations (1975), with a bracketed solve for long arcs.
// https://www.ngs.noaa.gov/PUBS_LIB/inverse.pdf
public static class Wgs84Geodesic
{
    internal const double SemiMajorAxis = 6_378_137;
    internal const double Flattening = 1 / 298.257223563;
    private const double MinorAxis = SemiMajorAxis * (1 - Flattening);
    private const double Radians = Math.PI / 180;
    private const double AngularTolerance = 1e-14;
    private const int LocalIterations = 16;
    private const int Bisections = 64;

    public static double DistanceMetres(Wgs84Point from, Wgs84Point to)
    {
        Validate(from);
        Validate(to);
        double degrees = Math.Abs(to.Longitude - from.Longitude);
        if (degrees > 180) degrees = 360 - degrees;
        if (from.Latitude == to.Latitude && (degrees == 0 || Math.Abs(from.Latitude) == 90))
            return 0;

        double u1 = ReducedLatitude(from.Latitude);
        double u2 = ReducedLatitude(to.Latitude);
        var (s1, c1) = Math.SinCos(u1);
        var (s2, c2) = Math.SinCos(u2);
        double longitude = degrees * Radians;

        // Short GPX legs converge rapidly by fixed-point iteration.
        if (degrees <= 90)
        {
            double lambda = longitude;
            for (int i = 0; i < LocalIterations; i++)
            {
                var arc = Evaluate(lambda, false);
                double next = longitude + arc.Correction;
                if (Math.Abs(next - lambda) <= AngularTolerance)
                    return Evaluate(next, false).Length;
                lambda = next;
            }
        }

        // Near antipodes iterate on pi - lambda to retain precision. For
        // opposite reduced latitudes the shortest arc can reach pi on the
        // auxiliary sphere before the target longitude. Solve for azimuth there.
        double gap = (180 - degrees) * Radians;
        if (u1 == -u2 && gap <= HalfTurn(c1).Correction)
        {
            double lower = 0, upper = c1;
            for (int i = 0; i < Bisections; i++)
            {
                double mid = (lower + upper) / 2;
                if (HalfTurn(mid).Correction < gap) lower = mid;
                else upper = mid;
            }
            return HalfTurn((lower + upper) / 2).Length;
        }

        double low = 0, high = gap;
        for (int i = 0; i < Bisections; i++)
        {
            double mid = (low + high) / 2;
            if (mid + Evaluate(mid, true).Correction < gap) low = mid;
            else high = mid;
        }
        return Evaluate((low + high) / 2, true).Length;

        Arc Evaluate(double angle, bool complementary)
        {
            var (sin, cos) = Math.SinCos(angle);
            if (complementary) cos = -cos;
            double x = c2 * sin;
            double y = complementary
                ? Math.Sin(u1 + u2) - s1 * c2 * (1 + cos)
                : Math.Sin(u2 - u1) + s1 * c2 * (1 - cos);
            double sinSigma = double.Hypot(x, y);
            double cosSigma = s1 * s2 + c1 * c2 * cos;
            if (sinSigma == 0) return cosSigma < 0 ? HalfTurn(0) : default;
            double sinAlpha = Math.Clamp(c1 * x / sinSigma, 0, 1);
            double cosSquared = 1 - sinAlpha * sinAlpha;
            double middle = cosSquared == 0 ? 0 : Math.Clamp(cosSigma - 2 * s1 * s2 / cosSquared, -1, 1);
            return new Arc(Math.Atan2(sinSigma, cosSigma), sinSigma, cosSigma, sinAlpha, cosSquared, middle);
        }
    }

    private static Arc HalfTurn(double sinAlpha) => new(Math.PI, 0, -1, sinAlpha, 1 - sinAlpha * sinAlpha, 0);

    private static double ReducedLatitude(double degrees) =>
        Math.Atan((1 - Flattening) * Math.Tan(degrees * Radians));

    private static void Validate(Wgs84Point point)
    {
        if (!double.IsFinite(point.Longitude) || !double.IsFinite(point.Latitude) ||
            Math.Abs(point.Longitude) > 180 || Math.Abs(point.Latitude) > 90)
            throw new ArgumentOutOfRangeException(nameof(point), "Expected WGS84 longitude and latitude in degrees.");
    }

    private readonly record struct Arc(double Sigma, double SinSigma, double CosSigma,
        double SinAlpha, double CosSquaredAlpha, double CosTwiceMiddle)
    {
        public double Correction
        {
            get
            {
                double c = Flattening / 16 * CosSquaredAlpha * (4 + Flattening * (4 - 3 * CosSquaredAlpha));
                double m = CosTwiceMiddle;
                return (1 - c) * Flattening * SinAlpha *
                    (Sigma + c * SinSigma * (m + c * CosSigma * (2 * m * m - 1)));
            }
        }

        public double Length
        {
            get
            {
                double u = CosSquaredAlpha * (SemiMajorAxis * SemiMajorAxis - MinorAxis * MinorAxis) /
                    (MinorAxis * MinorAxis);
                double a = 1 + u / 16384 * (4096 + u * (-768 + u * (320 - 175 * u)));
                double b = u / 1024 * (256 + u * (-128 + u * (74 - 47 * u)));
                double m = CosTwiceMiddle;
                double delta = b * SinSigma * (m + b / 4 * (CosSigma * (2 * m * m - 1)
                    - b / 6 * m * (4 * SinSigma * SinSigma - 3) * (4 * m * m - 3)));
                return MinorAxis * a * (Sigma - delta);
            }
        }
    }
}
