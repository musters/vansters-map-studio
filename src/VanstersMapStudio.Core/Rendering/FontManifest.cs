using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core.Rendering;

// Only metadata goes into the manifest. Embedded licence text is for local inspection.
public sealed record FontIdentity(string Family, string Face, string? Version, string? LicenceSha256)
{
    [JsonIgnore] public string? LicenceDescription { get; init; }
    public string UsageRights => LicenceSha256 == null
        ? "Unknown. Review the installed font licence."
        : "Review the embedded licence and applicable terms before use.";
}

// Offsets into the original UTF-16 string, without storing its contents.
public readonly record struct FontRun(int Start, int Length, int ResolvedIndex);

public sealed record TextMeasurement(ThemeFont Requested, ImmutableArray<FontIdentity> Resolved, ImmutableArray<FontRun> Runs,
    bool MissingFamily, bool GlyphFallback, ImmutableArray<int> UnsupportedCodePoints,
    float WidthPixels, float HeightPixels)
{
    public bool Substituted => MissingFamily || GlyphFallback || !UnsupportedCodePoints.IsEmpty;
    public bool MayClip { get; init; }
    [JsonIgnore] public bool IsAttribution { get; init; }
    [JsonIgnore] public PixelBounds? InkBounds { get; init; }
}

// Entries follow actual draw order, including frame-specific text.
public sealed record FontManifest(ImmutableArray<TextMeasurement> Labels);
