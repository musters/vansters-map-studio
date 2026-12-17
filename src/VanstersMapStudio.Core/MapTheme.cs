using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ActivityIcon>))]
public enum ActivityIcon { Hiking, Canoe, Vehicle }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ThemeFont(string Family, float SizePixels)
{
    private const int MaxFamilyLength = 128;
    private const int MaxFallbacks = 12;
    public ImmutableArray<string> Fallbacks { get; init; } =
        ["Segoe UI", "Arial", "Segoe UI Symbol", "Segoe UI Emoji"];

    [JsonIgnore]
    public IEnumerable<string> SearchOrder => Fallbacks.Prepend(Family).Distinct(StringComparer.OrdinalIgnoreCase);

    public void Validate()
    {
        if (!float.IsFinite(SizePixels) || SizePixels <= 0)
            throw new ArgumentOutOfRangeException(nameof(SizePixels));
        if (Fallbacks.IsDefault || Fallbacks.Length > MaxFallbacks)
            throw new ArgumentException($"Specify at most {MaxFallbacks} fallback families.");
        foreach (string family in Fallbacks.Prepend(Family))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(family);
            if (family.Length > MaxFamilyLength || family.Any(char.IsControl) || family.IndexOfAny(['/', '\\', ':']) >= 0)
                throw new ArgumentException("Specify a local font family name without a path.");
        }
    }

    // ImmutableArray's default equality compares backing arrays, including after a JSON round trip.
    public bool Equals(ThemeFont? other) => other != null && Family == other.Family &&
        SizePixels.Equals(other.SizePixels) && Fallbacks.IsDefault == other.Fallbacks.IsDefault &&
        Fallbacks.AsSpan().SequenceEqual(other.Fallbacks.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Family, SizePixels);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MapTheme : IJsonOnDeserialized, IJsonOnSerializing
{
    public const int CurrentVersion = 1;
    public required int SchemaVersion { get; init; }
    public required string Name { get; init; }
    public required Rgba Background { get; init; }
    public required Rgba Water { get; init; }
    public required Rgba Contours { get; init; }
    public required Rgba Route { get; init; }
    public required Rgba Progress { get; init; }
    public required Rgba Landmark { get; init; }
    public required Rgba Activity { get; init; }
    public required Rgba Text { get; init; }
    public required ThemeFont TitleFont { get; init; }
    public required ThemeFont LabelFont { get; init; }
    public required float RouteWidthPixels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StrokeCap RouteCap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public StrokeJoin RouteJoin { get; init; }
    public required float ProgressWidthPixels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OrientMarker { get; init; }
    public required ActivityIcon Icon { get; init; }
    public required float ActivitySizePixels { get; init; }
    public required float StarSizePixels { get; init; }

    public void Validate()
    {
        if (SchemaVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(SchemaVersion), "A positive theme version is required.");
        if (SchemaVersion != CurrentVersion)
            throw new NotSupportedException($"Unsupported theme version {SchemaVersion}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        ValidateFont(TitleFont);
        ValidateFont(LabelFont);
        CheckSize(RouteWidthPixels, nameof(RouteWidthPixels));
        if (!Enum.IsDefined(RouteCap)) throw new ArgumentOutOfRangeException(nameof(RouteCap));
        if (!Enum.IsDefined(RouteJoin)) throw new ArgumentOutOfRangeException(nameof(RouteJoin));
        CheckSize(ProgressWidthPixels, nameof(ProgressWidthPixels));
        CheckSize(ActivitySizePixels, nameof(ActivitySizePixels));
        CheckSize(StarSizePixels, nameof(StarSizePixels));
        if (!Enum.IsDefined(Icon))
            throw new ArgumentOutOfRangeException(nameof(Icon));
    }

    private static void ValidateFont(ThemeFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        font.Validate();
    }

    private static void CheckSize(float value, string field)
    {
        if (!float.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(field, "Use a finite, positive pixel size.");
    }

    void IJsonOnSerializing.OnSerializing() => Validate();

    void IJsonOnDeserialized.OnDeserialized()
    {
        try { Validate(); }
        catch (ArgumentException error) { throw new JsonException("Invalid theme settings.", error); }
    }
}

// Null fields inherit from the reusable theme, including after it is replaced.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ThemeOverrides
{
    public Rgba? Background { get; init; }
    public Rgba? Water { get; init; }
    public Rgba? Contours { get; init; }
    public Rgba? Route { get; init; }
    public Rgba? Progress { get; init; }
    public Rgba? Landmark { get; init; }
    public Rgba? Activity { get; init; }
    public Rgba? Text { get; init; }
    public ThemeFont? TitleFont { get; init; }
    public ThemeFont? LabelFont { get; init; }
    public float? RouteWidthPixels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrokeCap? RouteCap { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrokeJoin? RouteJoin { get; init; }
    public float? ProgressWidthPixels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OrientMarker { get; init; }
    public ActivityIcon? Icon { get; init; }
    public float? ActivitySizePixels { get; init; }
    public float? StarSizePixels { get; init; }

    internal MapTheme Resolve(MapTheme basis) => basis with
    {
        Background = Background ?? basis.Background,
        Water = Water ?? basis.Water,
        Contours = Contours ?? basis.Contours,
        Route = Route ?? basis.Route,
        Progress = Progress ?? basis.Progress,
        Landmark = Landmark ?? basis.Landmark,
        Activity = Activity ?? basis.Activity,
        Text = Text ?? basis.Text,
        TitleFont = TitleFont ?? basis.TitleFont,
        LabelFont = LabelFont ?? basis.LabelFont,
        RouteWidthPixels = RouteWidthPixels ?? basis.RouteWidthPixels,
        RouteCap = RouteCap ?? basis.RouteCap,
        RouteJoin = RouteJoin ?? basis.RouteJoin,
        ProgressWidthPixels = ProgressWidthPixels ?? basis.ProgressWidthPixels,
        OrientMarker = OrientMarker ?? basis.OrientMarker,
        Icon = Icon ?? basis.Icon,
        ActivitySizePixels = ActivitySizePixels ?? basis.ActivitySizePixels,
        StarSizePixels = StarSizePixels ?? basis.StarSizePixels
    };
}
