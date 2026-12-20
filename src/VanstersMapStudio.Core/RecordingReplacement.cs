using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public sealed record AffectedVisit(string Name, RouteOccurrence Previous, Landmark? Landmark,
    ImmutableArray<Minimap> Maps);

public sealed record VisitDecision(AffectedVisit Item, RouteOccurrence? Assignment, bool Remove);

// A proposed route has its own identity. It cannot be used as a saved composition
// until every association has been reviewed and the managed copy has succeeded.
public sealed class RecordingReplacement
{
    private readonly AdventureProject _owner;
    private readonly AdventureProject _candidate;
    private readonly ProjectProjection _projection;
    private readonly LandmarkRoute _lookup;
    private readonly ImmutableArray<Landmark> _landmarks;
    private readonly ImmutableArray<Minimap> _maps;
    private readonly ImmutableArray<ImmutableArray<Wgs84Point>> _previous;
    private readonly RecordedGpx _recording;
    public ImmutableArray<AffectedVisit> Items { get; }
    public double TotalMetres => _recording.Distances.TotalMetres;
    public int SampleCount => _recording.SampleCount;
    public int SegmentCount => _recording.Segments.Length;

    public RecordingReplacement(AdventureProject project, RecordedGpx recording, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (project.RouteSegments.IsEmpty || !recording.Distances.HasTravel)
            throw new InvalidDataException("Replacement needs an existing route and a new track with travel.");
        _owner = project;
        _previous = project.RouteSegments;
        _landmarks = project.Landmarks;
        _maps = project.Minimaps;
        _recording = recording;
        _candidate = new(project.Name, project.Activity, project.Title, project.Region, grid: project.Grid)
            { RouteSegments = recording.Geometry };
        _projection = new RouteGeometry(_candidate).GetBounds(token: token)!.Projection;
        ValidateLabels(project);
        _lookup = new(_candidate, _projection, recording.Distances, recording);
        var linked = _maps.ToLookup(map => map.LandmarkId);
        var items = ImmutableArray.CreateBuilder<AffectedVisit>();
        foreach (var landmark in _landmarks)
        {
            token.ThrowIfCancellationRequested();
            items.Add(new(landmark.Name, landmark.Occurrence, landmark, [.. linked[landmark.Id]]));
        }
        foreach (var map in linked[null])
        {
            token.ThrowIfCancellationRequested();
            items.Add(new(map.Name, map.Visit!, null, [map]));
        }
        Items = items.ToImmutable();
    }

    public ImmutableArray<LandmarkCandidate> Find(AffectedVisit item, double? metres, CancellationToken token)
    {
        const double radiusMetres = 50;
        return metres is double distance ? _lookup.AtDistance(distance, token) :
            _lookup.Near(_projection.Project(item.Previous.Location), radiusMetres, token);
    }

    private void ValidateLabels(AdventureProject project)
    {
        try { project.Labels.Validate(_projection); }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Check saved place labels against the replacement route’s UTM grid.", error);
        }
    }

    public void Validate(AdventureProject project, ImmutableArray<VisitDecision> decisions)
    {
        if (project != _owner || project.RouteSegments != _previous || project.Landmarks != _landmarks ||
            project.Minimaps != _maps || project.Grid != _candidate.Grid)
            throw new InvalidOperationException("The route or links changed. Review the replacement again.");
        ValidateLabels(project);
        if (decisions.IsDefault || decisions.Length != Items.Length)
            throw new InvalidOperationException("Resolve every affected visit before replacing the route.");
        for (int i = 0; i < Items.Length; i++)
        {
            var decision = decisions[i];
            if (decision.Item != Items[i] || decision.Remove == (decision.Assignment != null))
                throw new InvalidOperationException("Choose a new visit or explicitly remove each item.");
            if (decision.Assignment != null) _lookup.ValidateOccurrence(_candidate, decision.Assignment);
        }
    }

    internal void CheckRecording(RecordingImport import)
    {
        if (!ReferenceEquals(import.Recording, _recording) || import.Asset.Kind != AssetKind.Gpx ||
            import.Source.Origin != SourceOrigin.UserRecording || import.Asset.SourceId != import.Source.Id)
            throw new InvalidDataException("The imported recording differs from the reviewed track.");
    }
}

public sealed partial class AdventureProject
{
    public event EventHandler? RecordingChanged;

    public void ReplaceRecording(RecordingReplacement review, ImmutableArray<VisitDecision> decisions, RecordingImport import)
    {
        review.Validate(this, decisions);
        review.CheckRecording(import);
        var landmarks = ImmutableArray.CreateBuilder<Landmark>();
        var maps = new Dictionary<Guid, Minimap>();
        foreach (var decision in decisions)
        {
            if (decision.Remove) continue;
            var visit = decision.Assignment! with { RouteId = import.Asset.Id };
            if (decision.Item.Landmark is { } landmark)
                landmarks.Add(landmark with { Occurrence = visit });
            foreach (var map in decision.Item.Maps)
                maps.Add(map.Id, map.LandmarkId == null ? map with { Visit = visit } : map);
        }
        var nextMaps = Minimaps.Where(map => maps.ContainsKey(map.Id)).Select(map => maps[map.Id]).ToImmutableArray();
        var nextLandmarks = landmarks.ToImmutable();
        Sources.Register(import.Source);
        RegisterAsset(import.Asset);
        RecordingAssetId = import.Asset.Id;
        Recording = import.Recording;
        _segments = Recording.Geometry;
        Landmarks = nextLandmarks;
        Minimaps = nextMaps;
        RecordingChanged?.Invoke(this, EventArgs.Empty);
        LandmarksChanged?.Invoke(this, EventArgs.Empty);
        MinimapsChanged?.Invoke(this, EventArgs.Empty);
    }
}
