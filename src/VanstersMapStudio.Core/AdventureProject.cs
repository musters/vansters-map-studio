using System;
using System.Collections.Immutable;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

public enum AdventureActivity { Hiking, Canoeing, RoadTrip }

// Local display permission is separate from commercial video approval.
public sealed record ReferencePreviewPermission(MapSource Source, string ContentSha256);

public sealed partial class AdventureProject
{
    public Guid ProjectId { get; }
    public string Name { get; }
    public AdventureActivity Activity { get; }
    public string Title { get; }
    public string Region { get; }
    public ProjectOutput Output { get; private set; } = new(IntroTiming.DefaultSeconds, ExportPreset.Default);
    public IntroTiming Intro => Output.Timing;
    public event EventHandler? IntroChanged;

    // Move the hold and end together so only the travel interval changes.
    public void SetMarkerTravelSeconds(decimal seconds)
    {
        if (Output.Schedule is not { } schedule)
            throw new ArgumentException("Increase the intro to at least four frames first.");
        if (seconds <= 0 || seconds > decimal.MaxValue - Intro.Seconds || decimal.Round(seconds, IntroTiming.FractionDigits) != seconds)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        var starts = schedule.Starts;
        decimal change = seconds - (starts.HoldSeconds - starts.TravelSeconds);
        if (change == 0) return;
        SetOutput(Intro.Seconds + change, Output.Preset, starts with { HoldSeconds = starts.HoldSeconds + change });
    }

    public void SetIntroDuration(decimal seconds) => SetOutput(seconds, Output.Preset);

    public void SetOutput(decimal seconds, ExportPreset preset) => SetOutput(seconds, preset, Output.CustomPhases);

    public void SetOutput(decimal seconds, ExportPreset preset, PhaseStarts? customPhases) =>
        SetOutput(seconds, preset, customPhases, Output.Easing);

    public void SetOutput(decimal seconds, ExportPreset preset, PhaseStarts? customPhases, TravelEasing easing)
    {
        if (Intro.Seconds == seconds && Output.Preset == preset &&
            Output.CustomPhases == customPhases && Output.Easing == easing) return;
        Output = new ProjectOutput(seconds, preset, customPhases, easing);
        IntroChanged?.Invoke(this, EventArgs.Empty);
    }

    public LayerSettings Layers { get; private set; } = LayerSettings.Default;
    public event EventHandler? LayersChanged;

    public void SetLayers(LayerSettings layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (ReferenceAssetId.HasValue && layers.ReferenceRoute.Visible && ReferencePermission == null)
            throw new InvalidOperationException("Review the reference licence before showing the route.");
        if (Layers == layers) return;
        Layers = layers;
        LayersChanged?.Invoke(this, EventArgs.Empty);
    }

    public SafeMargins Margins { get; private set; } = SafeMargins.Default;
    public event EventHandler? MarginsChanged;

    public void SetMargins(SafeMargins margins)
    {
        ArgumentNullException.ThrowIfNull(margins);
        if (Margins == margins) return;
        Margins = margins;
        MarginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public MapLabels Labels { get; private set; }
    public event EventHandler? LabelsChanged;

    public void SetLabels(MapLabels labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        labels.Validate(Grid == null ? null : new ProjectProjection(Grid));
        if (Labels == labels) return;
        Labels = labels;
        LabelsChanged?.Invoke(this, EventArgs.Empty);
    }

    public DateOnly? Date { get; }
    public ProjectGrid? Grid { get; private set; }
    public OfflineMap? BaseMap { get; private set; }

    public void AttachBaseMap(OfflineMap map, ProjectGrid grid)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (BaseMap != null || (Grid != null && Grid != grid) || map.Extent == null ||
            map.Width <= 0 || map.Height <= 0 || !Assets.TryGetValue(map.AssetId, out var asset) ||
            asset.Kind != AssetKind.Map || Sources.Find(asset.SourceId)?.Origin == SourceOrigin.UserRecording)
            throw new System.IO.InvalidDataException("Invalid offline map reference or project grid.");
        map.Extent.Validate(new ProjectProjection(grid));
        Grid = grid;
        BaseMap = map;
    }
    private ImmutableArray<ImmutableArray<Wgs84Point>> _segments = [];
    public ImmutableArray<ImmutableArray<Wgs84Point>> RouteSegments { get => _segments; init => _segments = value; }
    public Guid? IconAssetId { get; private set; }
    public event EventHandler? IconChanged;

    public void SelectIcon(Guid? id)
    {
        if (id is Guid key && (!Assets.TryGetValue(key, out var asset) || asset.Kind != AssetKind.Icon ||
            Sources.Find(asset.SourceId)?.Origin is not (SourceOrigin.OriginalArtwork or SourceOrigin.ThirdParty)))
            throw new System.IO.InvalidDataException("Invalid custom icon reference.");
        if (IconAssetId == id) return;
        IconAssetId = id;
        IconChanged?.Invoke(this, EventArgs.Empty);
    }

    public Guid? ReferenceAssetId { get; private set; }
    public ReferencePreviewPermission? ReferencePermission { get; private set; }

    public void AttachReference(Guid id, ReferencePreviewPermission? permission)
    {
        if (ReferenceAssetId.HasValue || id == RecordingAssetId || !Assets.TryGetValue(id, out var asset) ||
            asset.Kind != AssetKind.Gpx || Sources.Find(asset.SourceId)?.Origin != SourceOrigin.ThirdParty)
            throw new System.IO.InvalidDataException("Invalid third-party reference GPX.");
        ReferenceAssetId = id;
        if (permission != null && permission == ReferenceTerms && !LicenceReview.MissingTerms(permission.Source))
            ReferencePermission = permission;
        else
            SetLayers(Layers with { ReferenceRoute = new(false, Layers.ReferenceRoute.OpacityPercent) });
    }

    public ReferencePreviewPermission? ReferenceTerms => ReferenceAssetId is Guid id
        ? new(Sources.Find(Assets[id].SourceId)!, Assets[id].Sha256) : null;

    public void ShowReference(ReferencePreviewPermission reviewed)
    {
        ArgumentNullException.ThrowIfNull(reviewed);
        if (reviewed != ReferenceTerms || LicenceReview.MissingTerms(reviewed.Source))
            throw new InvalidOperationException("Review the current reference licence and permitted use first.");
        ReferencePermission = reviewed;
        SetLayers(Layers with { ReferenceRoute = new(true, Layers.ReferenceRoute.OpacityPercent) });
    }

    public Guid? RecordingAssetId { get; private set; }
    public RecordedGpx? Recording { get; private set; }

    public RouteProcessingSettings Processing { get; private set; } = RouteProcessingSettings.Original;
    public event EventHandler? ProcessingChanged;

    public System.Collections.Generic.IEnumerable<Wgs84Point> DisplaySegment(int index) =>
        Processing.Display(_segments[index]);

    public void SetProcessing(RouteProcessingSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Processing == settings) return;
        if (RecordingAssetId == null)
            throw new InvalidOperationException("Import a recording before processing a route.");
        Processing = settings;
        ProcessingChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResetProcessing() => SetProcessing(RouteProcessingSettings.Original);

    public void ImportRecording(RecordingImport import)
    {
        if (!_segments.IsEmpty || RecordingAssetId.HasValue)
            throw new InvalidOperationException("This project already has a route.");
        Sources.Register(import.Source);
        RegisterAsset(import.Asset);
        _segments = import.Recording.Geometry;
        AttachRecording(import.Asset.Id, import.Recording);
    }

    public ImmutableArray<int>? UnverifiedOrder { get; private set; }
    public void AttachRecording(Guid id, RecordedGpx? recording, ImmutableArray<int>? pendingOrder = null)
    {
        if (Recording != null || (RecordingAssetId.HasValue && RecordingAssetId != id) ||
            !Assets.TryGetValue(id, out var asset) || asset.Kind != AssetKind.Gpx ||
            Sources.Find(asset.SourceId)?.Origin != SourceOrigin.UserRecording || _segments.IsEmpty)
            throw new System.IO.InvalidDataException("Invalid recorded GPX reference.");
        RecordingAssetId = id;
        Recording = recording;
        UnverifiedOrder = recording == null ? pendingOrder : null;
    }
    public MapSourceRegistry Sources { get; } = new();
    private ImmutableDictionary<Guid, ProjectAsset> _assets = ImmutableDictionary<Guid, ProjectAsset>.Empty;
    public ImmutableDictionary<Guid, ProjectAsset> Assets => _assets;

    public event EventHandler? AssetRegistered;

    public void RegisterAsset(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Id == Guid.Empty || !Enum.IsDefined(asset.Kind) || asset.ByteCount <= 0 ||
            string.IsNullOrWhiteSpace(asset.RelativePath) || !ContentHash.IsValid(asset.Sha256))
            throw new ArgumentException("Invalid managed asset metadata.", nameof(asset));
        ManagedAssetPath.Validate(asset.RelativePath);
        if (Sources.Find(asset.SourceId) == null)
            throw new ArgumentException("Register the asset source first.", nameof(asset));
        if (!ImmutableInterlocked.TryAdd(ref _assets, asset.Id, asset))
            throw new ArgumentException("This asset is already registered.", nameof(asset));
        AssetRegistered?.Invoke(this, EventArgs.Empty);
    }

    public CommercialUseReviews CommercialUse { get; init; } = new();
    public ProjectTheme Theme { get; init; } = ProjectTheme.CreateDefault();

    public AdventureProject(string name, AdventureActivity activity, string title, string region, DateOnly? date = null,
        ProjectGrid? grid = null, Guid? projectId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        if (!Enum.IsDefined(activity))
            throw new ArgumentOutOfRangeException(nameof(activity));

        if (projectId == Guid.Empty)
            throw new ArgumentException("A project ID cannot be empty.", nameof(projectId));
        ProjectId = projectId ?? Guid.NewGuid();
        Name = name.Trim();
        Activity = activity;
        Title = title.Trim();
        Region = region.Trim();
        Labels = MapLabels.Default(Title, Region);
        Date = date;
        Grid = grid == null ? null : new ProjectProjection(grid).Grid;
        if (activity != AdventureActivity.Hiking)
            Theme.SetOverrides(new ThemeOverrides
            {
                Icon = activity == AdventureActivity.Canoeing ? ActivityIcon.Canoe : ActivityIcon.Vehicle
            });
    }
}
