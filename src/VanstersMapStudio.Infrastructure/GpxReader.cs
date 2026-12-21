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

    private static XmlReader OpenReader(Stream input, ResourceLimits limits) =>
        XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = limits.FileBytes(InputKind.Gpx),
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        });

    private static string ReadHeader(XmlReader xml)
    {
        if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "gpx")
            throw new InvalidDataException("Select a GPX file.");
        string? version = xml.GetAttribute("version");
        string ns = xml.NamespaceURI;
        if (version is not ("1.0" or "1.1") ||
            ns != (version == "1.0" ? "http://www.topografix.com/GPX/1/0" : "http://www.topografix.com/GPX/1/1"))
            throw new InvalidDataException("Expected a GPX 1.0 or 1.1 document with the matching namespace.");
        return version;
    }

    // Reference geometry never enters the recorded sample, timing or distance pipeline.
    internal static ImmutableArray<ImmutableArray<MapPoint>> ReadReference(Stream input,
        ProjectProjection projection, ResourceLimits limits, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var bounded = new LimitedInputStream(input, InputKind.Gpx, limits);
        using var xml = OpenReader(bounded, limits);
        var lines = ImmutableArray.CreateBuilder<ImmutableArray<MapPoint>>();
        int count = 0, parts = 0;
        try
        {
            ReadHeader(xml);
            string ns = xml.NamespaceURI;
            foreach (string element in Children(xml, ns, token))
            {
                if (element == "rte") ReadLine("rtept");
                else if (element == "trk")
                    foreach (string child in Children(xml, ns, token))
                        if (child == "trkseg") ReadLine("trkpt");
            }
            while (xml.Read()) token.ThrowIfCancellationRequested();
            if (lines.Count == 0)
                throw new InvalidDataException("Choose a GPX with two distinct points in one route or track segment.");
            return lines.ToImmutable();

            void ReadLine(string pointName)
            {
                limits.AddSamples(parts, 1);
                parts++;
                var points = ImmutableArray.CreateBuilder<MapPoint>();
                int index = 0;
                foreach (string child in Children(xml, ns, token))
                {
                    if (child != pointName) continue;
                    limits.AddSamples(count, 1);
                    count++;
                    var point = projection.Project(ReadPosition(xml, parts, null, ++index));
                    if (points.Count == 0 || points[^1] != point) points.Add(point);
                }
                if (points.Count >= 2) lines.Add(points.ToImmutable());
            }
        }
        catch (XmlException error)
        {
            throw new InvalidDataException("Invalid reference GPX. Check the XML and remove any DTD.", error);
        }
    }

    private static RecordedGpx Parse(Stream input, ResourceLimits limits, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var bounded = new LimitedInputStream(input, InputKind.Gpx, limits);
        using var xml = OpenReader(bounded, limits);
        string version = ReadHeader(xml);
        string ns = xml.NamespaceURI;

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
                segments.Add(new RecordedSegment(track, samples.ToImmutable()) { SourceNumber = segmentNumber });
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

    private static Wgs84Point ReadPosition(XmlReader xml, int track, int? segment, int point)
    {
        double Coordinate(string attribute, string axis, int limit)
        {
            if (double.TryParse(xml.GetAttribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                && double.IsFinite(value) && Math.Abs(value) <= limit)
                return value;
            string location = segment.HasValue ? $"Track {track}, segment {segment}, point {point}"
                : $"Reference part {track}, point {point}";
            throw new InvalidDataException($"{location} has missing or invalid {axis}. " +
                $"Expected a finite value from -{limit} to {limit} degrees. Check the source GPX.");
        }

        return new(Coordinate("lon", "longitude", 180), Coordinate("lat", "latitude", 90));
    }

    private static RecordedSample ReadSample(XmlReader xml, string ns, char[] field,
        int track, int segment, int point, CancellationToken token)
    {
        var position = ReadPosition(xml, track, segment, point);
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
        return new RecordedSample(position, elevation, time);
    }

    private static double Number(string? text)
    {
        double number = text == null ? double.NaN : XmlConvert.ToDouble(text);
        if (!double.IsFinite(number))
            throw new InvalidDataException("Expected finite longitude, latitude and elevation values.");
        return number;
    }
}
