using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Infrastructure;

// Keep the file schema explicit. Neither application settings nor the selected
// folder or last-save receipt belongs to a portable project.
internal sealed record ProjectDocument(
    int Version, string Name, AdventureActivity Activity, string Title, string Region, DateOnly? Date,
    ProjectGrid? Grid, ImmutableArray<ImmutableArray<Wgs84Point>> RouteSegments,
    ProjectTheme Theme, ImmutableArray<MapSource> Sources, ImmutableArray<ProjectAsset> Assets,
    ImmutableArray<CommercialUseApproval> Approvals, Guid ProjectId = default)
{
    internal const int CurrentVersion = 2;
    public decimal IntroSeconds { get; init; } = IntroTiming.DefaultSeconds;
    public ExportPreset Preset { get; init; } = ExportPreset.Default;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PhaseStarts? CustomPhases { get; init; }
    public TravelEasing Easing { get; init; } = TravelEasing.Linear;
    public LayerSettings Layers { get; init; } = LayerSettings.Default;
    public SafeMargins Margins { get; init; } = SafeMargins.Default;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MapLabels? Labels { get; init; }
    public ImmutableArray<Minimap> Minimaps { get; init; } = [];
    public ImmutableArray<Landmark> Landmarks { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? IconAssetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OfflineMap? BaseMap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? RecordingAssetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<int>? SegmentOrder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ReferenceAssetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReferencePreviewPermission? ReferencePermission { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RouteProcessingSettings? Processing { get; init; }
    internal bool WasMigrated { get; init; }

    internal static ProjectDocument Capture(AdventureProject project) => Capture(project, project.Output);

    private static ProjectDocument Capture(AdventureProject project, ProjectOutput output) => new(
        CurrentVersion, project.Name, project.Activity, project.Title, project.Region, project.Date,
        project.Grid, project.RouteSegments, new ProjectTheme(project.Theme.Defaults, project.Theme.Overrides),
        project.Sources.Records, [.. project.Assets.Values.OrderBy(asset => asset.Id)],
        project.CommercialUse.Approvals, project.ProjectId)
        {
            Margins = project.Margins,
            IntroSeconds = output.Timing.Seconds,
            Preset = output.Preset,
            CustomPhases = output.CustomPhases,
            Easing = output.Easing,
            Layers = project.Layers,
            Landmarks = project.Landmarks,
            Minimaps = project.Minimaps,
            Labels = project.Labels == MapLabels.Default(project.Title, project.Region) ? null : project.Labels,
            IconAssetId = project.IconAssetId,
            BaseMap = project.BaseMap,
            RecordingAssetId = project.RecordingAssetId,
            SegmentOrder = project.Recording?.SourceOrder is { IsEmpty: false } order ? order : project.UnverifiedOrder,
            ReferenceAssetId = project.ReferenceAssetId,
            ReferencePermission = project.ReferencePermission,
            Processing = project.Processing == RouteProcessingSettings.Original ? null : project.Processing
        };
}

internal static class ProjectSchema
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<AdventureActivity>() }
    };

    internal static Task WriteAsync(Stream output, ProjectDocument document, CancellationToken token) =>
        JsonSerializer.SerializeAsync(output, document, Options, token);

    // Read the version independently of the current model. A future document
    // may have completely different properties, including before Version.
    internal static async Task<ProjectDocument> ReadAsync(Stream input, ResourceLimits limits, CancellationToken token)
    {
        using var bounded = new LimitedInputStream(input, InputKind.Project, limits);
        using var json = await JsonDocument.ParseAsync(bounded,
            new JsonDocumentOptions { AllowDuplicateProperties = false }, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var field) ||
            field.ValueKind != JsonValueKind.Number || !field.TryGetInt32(out int version) || version < 1)
            throw new InvalidDataException("Missing or invalid project format version.");
        if (version > ProjectDocument.CurrentVersion)
            throw new FutureProjectVersionException(version);

        // Count samples before allocating the typed arrays for route geometry.
        if (!root.TryGetProperty("RouteSegments", out var segments) || segments.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Missing or invalid route segment list.");
        limits.AddSamples(0, segments.GetArrayLength());
        if (root.TryGetProperty("SegmentOrder", out var order) &&
            (order.ValueKind != JsonValueKind.Array || order.GetArrayLength() != segments.GetArrayLength()))
            throw new InvalidDataException("Invalid segment order length.");
        long samples = 0;
        foreach (var segment in segments.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (segment.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Each route segment must be an array of coordinates.");
            samples = limits.AddSamples(samples, segment.GetArrayLength());
        }

        if (root.TryGetProperty("Labels", out var labels) && labels.ValueKind != JsonValueKind.Null &&
            (labels.ValueKind != JsonValueKind.Object || !labels.TryGetProperty("Places", out var places) ||
             places.ValueKind != JsonValueKind.Array || places.GetArrayLength() > MapLabels.MaxPlaces))
            throw new InvalidDataException("Invalid map label list.");

        var document = root.Deserialize<ProjectDocument>(Options)!;
        if (document.SegmentOrder is { } permutation)
        {
            if (document.RecordingAssetId == null) throw new InvalidDataException("Segment order requires a recording.");
            SegmentOrdering.Invert(permutation, document.RouteSegments.Length, token);
        }
        return version switch
        {
            1 when !root.TryGetProperty("ProjectId", out _) => MigrateV1(document),
            2 when document.ProjectId != Guid.Empty => document,
            _ => throw new InvalidDataException("The project identity does not match its format version.")
        };
    }

    private static ProjectDocument MigrateV1(ProjectDocument legacy) =>
        legacy with { Version = 2, ProjectId = Guid.NewGuid(), WasMigrated = true };
}
