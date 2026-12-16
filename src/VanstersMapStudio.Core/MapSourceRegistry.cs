using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core;

[JsonConverter(typeof(JsonStringEnumConverter<SourceOrigin>))]
public enum SourceOrigin { UserRecording, OriginalArtwork, ThirdParty }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MapSource
{
    public required Guid Id { get; init; }
    public required SourceOrigin Origin { get; init; }
    public required string Provider { get; init; }
    public required string DatasetVersion { get; init; }
    public required string Licence { get; init; }
    public required string Attribution { get; init; }
    public required DateOnly AcquiredOn { get; init; }
    public required string PermittedUse { get; init; }
    public string? PublicUrl { get; init; }

    [JsonIgnore]
    public bool IsLocal => Origin is SourceOrigin.UserRecording or SourceOrigin.OriginalArtwork;

    internal void Validate()
    {
        if (Id == Guid.Empty)
            throw new ArgumentException("A source needs a stable ID.", nameof(Id));
        if (!Enum.IsDefined(Origin))
            throw new ArgumentOutOfRangeException(nameof(Origin));
        ArgumentException.ThrowIfNullOrWhiteSpace(Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(DatasetVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(Licence);
        ArgumentException.ThrowIfNullOrWhiteSpace(Attribution);
        ArgumentException.ThrowIfNullOrWhiteSpace(PermittedUse);
        if (AcquiredOn == default)
            throw new ArgumentException("Enter an acquisition date.", nameof(AcquiredOn));

        // Credit metadata only. Never fetch the URL or infer ownership from it.
        if (PublicUrl != null && (!Uri.TryCreate(PublicUrl, UriKind.Absolute, out var uri)
            || !uri.IsWellFormedOriginalString() || uri.Scheme is not ("http" or "https")
            || uri.IsLoopback || uri.UserInfo.Length != 0 || uri.Host.Length == 0))
            throw new ArgumentException("Use an HTTP or HTTPS source URL without credentials, or omit it.", nameof(PublicUrl));
    }
}

// Layer visibility belongs to the composition. Resolve its current snapshot
// without duplicating visibility or attribution state in the registry.
public sealed record LayerSource(
    [property: JsonRequired] string LayerName,
    [property: JsonRequired] Guid SourceId,
    [property: JsonRequired] bool IsVisible);

public sealed record ResolvedLayerSource(string LayerName, MapSource Source);

public sealed class MapSourceRegistry
{
    private readonly Dictionary<Guid, MapSource> _sources = new();
    public ImmutableArray<MapSource> Records => [.. _sources.Values];

    public MapSourceRegistry() { }

    [JsonConstructor]
    public MapSourceRegistry(ImmutableArray<MapSource> records)
    {
        if (records.IsDefault)
            throw new ArgumentException("The source list is missing.", nameof(records));
        foreach (var source in records)
            Register(source);
    }

    public event EventHandler? Changed;

    public void Register(MapSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Validate();
        if (!_sources.TryAdd(source.Id, source))
            throw new ArgumentException("This source ID is already registered.", nameof(source));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public MapSource? Find(Guid sourceId) => _sources.GetValueOrDefault(sourceId);

    public ImmutableArray<ResolvedLayerSource> ResolveVisible(IEnumerable<LayerSource> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var result = ImmutableArray.CreateBuilder<ResolvedLayerSource>();
        foreach (var layer in layers)
        {
            ArgumentNullException.ThrowIfNull(layer);
            if (!layer.IsVisible)
                continue;
            ArgumentException.ThrowIfNullOrWhiteSpace(layer.LayerName);
            if (!_sources.TryGetValue(layer.SourceId, out var source))
                throw new InvalidOperationException(
                    $"Layer “{layer.LayerName}” has no registered source. Link its source or hide the layer.");
            result.Add(new(layer.LayerName, source));
        }
        return result.ToImmutable();
    }
}
