using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

// StartIndex and StartIndex + 1 refer to consecutive original samples.
public sealed record RouteOccurrence(
    [property: JsonRequired] Guid RouteId,
    [property: JsonRequired] int SegmentIndex,
    [property: JsonRequired] int StartIndex,
    [property: JsonRequired] double Fraction,
    [property: JsonRequired] Wgs84Point Location,
    [property: JsonRequired] double DistanceMetres);

[JsonConverter(typeof(JsonStringEnumConverter<LandmarkIcon>))]
public enum LandmarkIcon { Star, Diamond, Triangle, Square }

public sealed record LandmarkStyle
{
    public const int MaxDescription = 512;
    public LandmarkIcon Icon { get; init; } = LandmarkIcon.Star;
    public Rgba? Color { get; init; }
    public string Description { get; init; } = "";
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
    public int FadeMilliseconds { get; init; }
    public int ScaleMilliseconds { get; init; }
    public int HoldMilliseconds { get; init; }

    public void Validate()
    {
        if (FadeMilliseconds < 0 || ScaleMilliseconds < 0 || HoldMilliseconds < 0)
            throw new ArgumentException("Animation durations cannot be negative.");
        if (!Enum.IsDefined(Icon) || Color is { A: not 255 })
            throw new ArgumentException("Choose a landmark icon and an opaque color.");
        if (Description == null || Description.Length > MaxDescription || Description.Contains('\0'))
            throw new ArgumentException($"Enter a description of up to {MaxDescription} characters.");
    }
}

public sealed record Landmark(Guid Id, string Name, RouteOccurrence Occurrence)
{
    public LandmarkStyle Style { get; init; } = new();
}
public sealed record LandmarkCandidate(RouteOccurrence Occurrence, DateTimeOffset? TimeUtc);

public sealed partial class AdventureProject
{
    public ImmutableArray<Landmark> Landmarks { get; private set; } = [];
    public event EventHandler? LandmarksChanged;

    public Landmark EditLandmark(Landmark original, string label, LandmarkStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        style.Validate();
        if (string.IsNullOrWhiteSpace(label) || label.Length > MapLabels.MaxPlaceLength || label.Contains('\0'))
            throw new ArgumentException($"Enter a label up to {MapLabels.MaxPlaceLength} characters.");
        int index = Landmarks.IndexOf(original);
        if (index < 0) throw new InvalidOperationException("The landmark changed. Select it again.");
        var updated = original with { Name = label.Trim(), Style = style };
        if (updated == original) return original;
        Landmarks = Landmarks.SetItem(index, updated);
        LandmarksChanged?.Invoke(this, EventArgs.Empty);
        return updated;
    }

    public bool TryDeleteLandmark(Landmark original, Func<ImmutableArray<Minimap>, bool> confirm)
    {
        var landmarks = Landmarks;
        var maps = Minimaps;
        int index = landmarks.IndexOf(original);
        if (index < 0) return false;

        ImmutableArray<Minimap> linked = [.. maps.Where(map => map.LandmarkId == original.Id)];
        // A modal confirmation can dispatch more work. Only apply the reviewed change.
        if (!confirm(linked) || landmarks != Landmarks || maps != Minimaps) return false;

        var remaining = linked.IsEmpty ? maps : maps.RemoveAll(map => map.LandmarkId == original.Id);
        Landmarks = landmarks.RemoveAt(index);
        Minimaps = remaining;
        // Both notifications must expose the same complete history entry.
        LandmarksChanged?.Invoke(this, EventArgs.Empty);
        if (!linked.IsEmpty) MinimapsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public Landmark AddLandmark(string name, RouteOccurrence occurrence, LandmarkRoute route)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var item = new Landmark(Guid.NewGuid(), name.Trim(), occurrence);
        route.Validate(this, item);
        Landmarks = Landmarks.Add(item);
        LandmarksChanged?.Invoke(this, EventArgs.Empty);
        return item;
    }

    private LandmarkRoute PrepareLandmarkRoute(CancellationToken token)
    {
        var bounds = new RouteGeometry(this).GetBounds(token: token)
            ?? throw new InvalidDataException("A saved visit needs a recorded route.");
        return new LandmarkRoute(this, bounds.Projection, RouteDistances.Measure(RouteSegments, token));
    }

    public void RestoreLandmarks(ImmutableArray<Landmark> items, CancellationToken token)
    {
        if (items.IsDefault || !Landmarks.IsEmpty) throw new InvalidDataException("Invalid landmark list.");
        if (items.IsEmpty) return;
        var route = PrepareLandmarkRoute(token);
        var ids = new HashSet<Guid>();
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            route.Validate(this, item);
            if (item.Style == null) throw new InvalidDataException("Missing landmark style.");
            try { item.Style.Validate(); }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid landmark style.", error); }
            if (!ids.Add(item.Id)) throw new InvalidDataException("Duplicate landmark ID.");
        }
        Landmarks = items;
    }
}

// Search the projected stroke, but retain distance and time on the original samples.
public sealed class LandmarkRoute
{
    private const int MaxCandidates = 256;
    private readonly Guid _id;
    private readonly RouteGeometry _route;
    private readonly RecordedGpx? _recording;
    private readonly ProjectProjection _projection;
    private readonly RouteDistances _distances;

    internal LandmarkRoute(AdventureProject project, ProjectProjection projection, RouteDistances distances,
        RecordedGpx? proposed = null)
    {
        if (!distances.Matches(project)) throw new ArgumentException("The route has changed.");
        _id = project.RecordingAssetId ?? project.ProjectId;
        _route = new RouteGeometry(project);
        _recording = proposed ?? project.Recording;
        _projection = projection;
        _distances = distances;
    }

    public ImmutableArray<LandmarkCandidate> AtDistance(double metres, CancellationToken token = default)
    {
        if (!double.IsFinite(metres) || metres < 0 || metres > _distances.TotalMetres)
            throw new ArgumentException($"Enter a distance from 0 to {_distances.TotalMetres:G} metres.");
        var found = ImmutableArray.CreateBuilder<LandmarkCandidate>();
        foreach (var leg in _route.Legs(token))
        {
            var distances = _distances.CumulativeMetres[leg.SegmentIndex];
            double from = distances[leg.StartIndex], to = distances[leg.StartIndex + 1];
            if (from > metres) break;
            if (to > from && metres <= to && (found.Count == 0 || found[^1].Occurrence.SegmentIndex != leg.SegmentIndex))
                Add(found, leg, (metres - from) / (to - from));
        }
        return found.ToImmutable();
    }

    public ImmutableArray<LandmarkCandidate> Near(MapPoint point, double radius, CancellationToken token = default)
    {
        if (!double.IsFinite(radius) || radius <= 0 || !double.IsFinite(point.Easting) || !double.IsFinite(point.Northing))
            throw new ArgumentException("Select a finite map position and positive search radius.");
        var found = ImmutableArray.CreateBuilder<LandmarkCandidate>();
        RouteLeg? previous = null;
        bool pendingEnd = false;
        // Each local minimum is a visit. A shared vertex is one arrival, even
        // across stationary samples. Never compare vertices across a gap.
        foreach (var leg in _route.Legs(token))
        {
            if (leg.From == leg.To) continue;
            var a = _projection.Project(leg.From);
            var b = _projection.Project(leg.To);
            double dx = b.Easting - a.Easting, dy = b.Northing - a.Northing;
            double lengthSquared = dx * dx + dy * dy;
            if (lengthSquared == 0) continue;
            double x = point.Easting - a.Easting, y = point.Northing - a.Northing;
            double fraction = Math.Clamp((dx * x + dy * y) / lengthSquared, 0, 1);
            bool near = double.Hypot(x - fraction * dx, y - fraction * dy) <= radius;
            bool first = previous?.SegmentIndex != leg.SegmentIndex;
            if (pendingEnd && (first || fraction == 0)) Add(found, previous!.Value, 1);
            if (near && fraction < 1 && (first || fraction > 0)) Add(found, leg, fraction);
            pendingEnd = near && fraction == 1;
            previous = leg;
        }
        if (pendingEnd) Add(found, previous!.Value, 1);
        return found.ToImmutable();
    }

    private void Add(ImmutableArray<LandmarkCandidate>.Builder found, RouteLeg leg, double fraction)
    {
        if (found.Count >= MaxCandidates)
            throw new ArgumentException("Too many nearby visits. Zoom in or search by distance.");
        var occurrence = Locate(leg, fraction);
        DateTimeOffset? time = null;
        if (_recording != null)
        {
            var samples = _recording.Segments[leg.SegmentIndex].Samples;
            var start = samples[leg.StartIndex].TimeUtc;
            var end = samples[leg.StartIndex + 1].TimeUtc;
            if (fraction == 0) time = start;
            else if (fraction == 1) time = end;
            else if (start.HasValue && end > start)
            {
                long ticks = (end.Value - start.Value).Ticks;
                time = start.Value.AddTicks(Math.Min(ticks, (long)(ticks * fraction)));
            }
        }
        found.Add(new(occurrence, time));
    }

    private RouteOccurrence Locate(RouteLeg leg, double fraction)
    {
        var distances = _distances.CumulativeMetres[leg.SegmentIndex];
        double from = distances[leg.StartIndex], to = distances[leg.StartIndex + 1];
        if (to <= from) throw new InvalidDataException("A landmark needs a moving route interval.");
        double metres = fraction == 1 ? to : from + fraction * (to - from);
        var location = fraction == 0 ? leg.From : fraction == 1 ? leg.To :
            _projection.Unproject(new RoutePosition(leg, fraction, metres).Project(_projection));
        return new(_id, leg.SegmentIndex, leg.StartIndex, fraction, location, metres);
    }

    internal void Validate(AdventureProject project, Landmark item)
    {
        if (item?.Occurrence is not { } o || item.Id == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > MapLabels.MaxPlaceLength || item.Name.Contains('\0'))
            throw new InvalidDataException("Invalid landmark or recording occurrence.");
        ValidateOccurrence(project, o);
    }

    internal void ValidateOccurrence(AdventureProject project, RouteOccurrence o)
    {
        const string error = "Invalid recording occurrence.";
        if (!_distances.Matches(project) || o.RouteId != (project.RecordingAssetId ?? project.ProjectId) || o.RouteId != _id ||
            !double.IsFinite(o.Fraction) || o.Fraction is < 0 or > 1 ||
            (uint)o.SegmentIndex >= (uint)project.RouteSegments.Length)
            throw new InvalidDataException(error);
        var part = project.RouteSegments[o.SegmentIndex];
        if (o.StartIndex < 0 || o.StartIndex >= part.Length - 1) throw new InvalidDataException(error);
        var expected = Locate(new(o.SegmentIndex, o.StartIndex, part[o.StartIndex], part[o.StartIndex + 1]), o.Fraction);
        const double degreeTolerance = 1e-9, metreTolerance = 1e-5;
        if (!(Math.Abs(expected.DistanceMetres - o.DistanceMetres) <= metreTolerance &&
              Math.Abs(expected.Location.Latitude - o.Location.Latitude) <= degreeTolerance &&
              Math.Abs(expected.Location.Longitude - o.Location.Longitude) <= degreeTolerance))
            throw new InvalidDataException(error);
    }
}
