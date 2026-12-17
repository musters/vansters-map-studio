using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Xml;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Infrastructure;

internal static class GpxReader
{
    // The caller runs this forward-only reader on a worker and owns the input.
    internal static RecordedGpx Read(Stream input, ResourceLimits limits, CancellationToken token)
    {
        try { return Parse(input, limits, token); }
        catch (Exception error) when (error is XmlException or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Invalid GPX XML, number or timestamp. Check the track export. DTDs are prohibited.", error);
        }
    }

    private static RecordedGpx Parse(Stream input, ResourceLimits limits, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var bounded = new LimitedInputStream(input, InputKind.Gpx, limits);
        using var xml = XmlReader.Create(bounded, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = limits.FileBytes(InputKind.Gpx),
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        });
        if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "gpx")
            throw new InvalidDataException("Select a GPX recording.");
        string? version = xml.GetAttribute("version");
        string ns = xml.NamespaceURI;
        if (version is not ("1.0" or "1.1") ||
            ns != (version == "1.0" ? "http://www.topografix.com/GPX/1/0" : "http://www.topografix.com/GPX/1/1"))
            throw new InvalidDataException("Expected a GPX 1.0 or 1.1 document with the matching namespace.");

        var segments = ImmutableArray.CreateBuilder<RecordedSegment>();
        var geometry = ImmutableArray.CreateBuilder<ImmutableArray<Wgs84Point>>();
        int tracks = 0, count = 0;
        const int maxFieldCharacters = 256;
        var field = new char[maxFieldCharacters];
        foreach (string element in Children(xml, ns, token))
        {
            if (element != "trk") continue;
            int track = tracks++;
            int segmentNumber = 0;
            foreach (string child in Children(xml, ns, token))
            {
                if (child != "trkseg") continue;
                segmentNumber++;
                var samples = ImmutableArray.CreateBuilder<RecordedSample>();
                var points = ImmutableArray.CreateBuilder<Wgs84Point>();
                foreach (string item in Children(xml, ns, token))
                {
                    if (item != "trkpt") continue;
                    limits.AddSamples(count, 1);
                    var sample = ReadSample(xml, ns, field, track + 1, segmentNumber, samples.Count + 1, token);
                    samples.Add(sample);
                    points.Add(sample.Position);
                    count++;
                }
                // Empty segments also consume storage, even without any samples.
                limits.AddSamples(segments.Count, 1);
                segments.Add(new RecordedSegment(track, samples.ToImmutable()));
                geometry.Add(points.ToImmutable());
            }
        }
        while (xml.Read()) token.ThrowIfCancellationRequested();
        if (count == 0 && segments.Count > 0)
            throw new InvalidDataException($"All {segments.Count:N0} recorded segments are empty. Select a GPX with track points.");
        if (count == 0)
            throw new InvalidDataException("No recorded track points found. Select a track export with trkseg and trkpt elements.");
        var recorded = segments.ToImmutable();
        var original = geometry.ToImmutable();
        var distances = RouteDistances.Measure(original, token);
        return new RecordedGpx(version, tracks, recorded, original, count,
            RouteReview.Inspect(recorded, distances, token), distances);
    }

    // Only immediate GPX children count. Never interpret extension payloads as tracks.
    private static IEnumerable<string> Children(XmlReader xml, string ns, CancellationToken token)
    {
        if (xml.IsEmptyElement) yield break;
        int depth = xml.Depth;
        const int maxDepth = 64;
        while (xml.Read() && xml.Depth > depth)
        {
            token.ThrowIfCancellationRequested();
            if (xml.Depth > maxDepth)
                throw new InvalidDataException("GPX nesting is too deep.");
            if (xml.Depth == depth + 1 && xml.NodeType == XmlNodeType.Element && xml.NamespaceURI == ns)
                yield return xml.LocalName;
        }
    }

    private static RecordedSample ReadSample(XmlReader xml, string ns, char[] field,
        int track, int segment, int point, CancellationToken token)
    {
        double Coordinate(string attribute, string axis, int limit)
        {
            if (double.TryParse(xml.GetAttribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value) && Math.Abs(value) <= limit)
                return value;
            throw new InvalidDataException($"Track {track}, segment {segment}, point {point} has missing or invalid {axis}. " +
                $"Expected a finite value from -{limit} to {limit} degrees. Check the source GPX.");
        }

        double lon = Coordinate("lon", "longitude", 180);
        double lat = Coordinate("lat", "latitude", 90);
        double? elevation = null;
        DateTimeOffset? time = null;
        foreach (string name in Children(xml, ns, token))
        {
            if (name is not ("ele" or "time")) continue;
            int length = 0;
            if (!xml.IsEmptyElement)
            {
                while (xml.Read() && xml.NodeType != XmlNodeType.EndElement)
                {
                    token.ThrowIfCancellationRequested();
                    if (!xml.HasValue)
                        throw new InvalidDataException("Unexpected nested GPX field.");
                    int n;
                    while ((n = xml.ReadValueChunk(field, length, field.Length - length)) > 0)
                    {
                        length += n;
                        if (length == field.Length)
                            throw new InvalidDataException("Elevation or timestamp is too long.");
                    }
                }
            }
            string value = new string(field, 0, length).Trim();
            if (value.Length == 0 || xml.NodeType != XmlNodeType.EndElement)
                throw new InvalidDataException("Expected a single elevation or timestamp value.");
            if (name == "ele" && elevation == null)
                elevation = Number(value);
            else if (name == "time" && time == null)
            {
                if (!value.Contains('T')) throw new InvalidDataException("Expected a GPX date and time.");
                // GPX timestamps without an explicit zone are UTC, independent of the PC time zone.
                if (!value.EndsWith('Z') && value.LastIndexOfAny(['+', '-']) < value.IndexOf('T'))
                    value += "Z";
                time = XmlConvert.ToDateTimeOffset(value).ToUniversalTime();
            }
            else throw new InvalidDataException("Duplicate elevation or time on a track point.");
        }
        return new RecordedSample(new Wgs84Point(lon, lat), elevation, time);
    }

    private static double Number(string? text)
    {
        double number = text == null ? double.NaN : XmlConvert.ToDouble(text);
        if (!double.IsFinite(number))
            throw new InvalidDataException("Expected finite longitude, latitude and elevation values.");
        return number;
    }
}
