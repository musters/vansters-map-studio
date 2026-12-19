using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core;

[JsonConverter(typeof(JsonStringEnumConverter<MinimapLabels>))]
public enum MinimapLabels { Full, Name, None }

public sealed record MinimapLayout
{
    // Missing settings in older projects retain the original rectangular panel.
    public static MinimapLayout Default { get; } = new() { CornerRadius = 24, Padding = 16 };
    public int OpacityPercent { get; init; } = 100;
    public int CornerRadius { get; init; }
    public int Padding { get; init; }
    public MinimapLabels Labels { get; init; } = MinimapLabels.Full;

    // A square inset by this amount stays inside the circular corner arcs.
    [JsonIgnore] public int Inset => Math.Max(Padding, (int)Math.Ceiling(CornerRadius * (1 - Math.Sqrt(0.5))));

    public void Validate(FrameSize size)
    {
        int shorter = Math.Min(size.Width, size.Height);
        if (OpacityPercent is < 0 or > 100) throw new ArgumentException("Enter panel opacity from 0 to 100 percent.");
        if (CornerRadius < 0 || CornerRadius > shorter / 2)
            throw new ArgumentException("Use a corner radius from zero to half the shorter side.");
        if (Padding < 0 || Padding * 2L >= shorter)
            throw new ArgumentException("Padding must be nonnegative and leave room inside the panel.");
        if (!Enum.IsDefined(Labels)) throw new ArgumentException("Choose a label density.");
    }

    public PixelBounds Content(FrameSize size, SafeMargins margins)
    {
        var title = margins.Title(size);
        return new(Math.Max(title.Left, Inset), Math.Max(title.Top, Inset),
            Math.Min(title.Right, size.Width - Inset), Math.Min(title.Bottom, size.Height - Inset));
    }
}

public sealed record MinimapCamera
{
    public const double MaximumZoom = 4096;
    public bool Local { get; init; }
    public double Zoom { get; init; } = 4;
    public double XPercent { get; init; } = 50;
    public double YPercent { get; init; } = 50;

    public void Validate()
    {
        if (Zoom is not (>= 1 and <= MaximumZoom))
            throw new ArgumentException($"Enter a zoom from 1 to {MaximumZoom}.");
        if (XPercent is not (>= 0 and <= 100) || YPercent is not (>= 0 and <= 100))
            throw new ArgumentException("Enter marker positions from 0 to 100 percent.");
    }
}

// Store exactly one anchor. A linked landmark owns its visit and styling.
public sealed record Minimap(Guid Id, string Name, int Width, int Height, Guid? LandmarkId, RouteOccurrence? Visit)
{
    public MinimapCamera Camera { get; init; } = new();
    public MinimapLayout Layout { get; init; } = new();
    [JsonIgnore] public FrameSize Size => new(Width, Height);

    public void ValidateSettings()
    {
        ArgumentNullException.ThrowIfNull(Camera);
        Camera.Validate();
        ArgumentNullException.ThrowIfNull(Layout);
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MapLabels.MaxPlaceLength || Name.Contains('\0'))
            throw new ArgumentException($"Enter a minimap name up to {MapLabels.MaxPlaceLength} characters.");
        if (Width <= 0 || Height <= 0 || (long)Width * Height > Array.MaxLength / FrameSize.BytesPerPixel)
            throw new ArgumentException("Enter positive pixel dimensions that fit in one BGRA frame.");
        Layout.Validate(Size);
    }
}

public sealed partial class AdventureProject
{
    public ImmutableArray<Minimap> Minimaps { get; private set; } = [];
    public event EventHandler? MinimapsChanged;

    public Landmark? LinkedLandmark(Minimap map) => map.LandmarkId is Guid id
        ? Landmarks.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidDataException("The linked landmark is missing.")
        : null;

    public void ApplyMinimap(Minimap map, Minimap? original, LandmarkRoute route)
    {
        map.ValidateSettings();
        if (map.Id == Guid.Empty || (map.LandmarkId == null) == (map.Visit == null))
            throw new InvalidDataException("Choose one landmark or route visit.");
        route.ValidateOccurrence(this, LinkedLandmark(map)?.Occurrence ?? map.Visit!);
        if (original == null)
        {
            if (Minimaps.Any(item => item.Id == map.Id)) throw new InvalidOperationException("Minimap already exists.");
            Minimaps = Minimaps.Add(map);
        }
        else
        {
            int index = Minimaps.IndexOf(original);
            if (index < 0 || original.Id != map.Id || original.LandmarkId != map.LandmarkId || original.Visit != map.Visit)
                throw new InvalidOperationException("The minimap changed. Open it again.");
            if (map == original) return;
            Minimaps = Minimaps.SetItem(index, map);
        }
        MinimapsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RestoreMinimaps(ImmutableArray<Minimap> maps, CancellationToken token)
    {
        if (maps.IsDefault || !Minimaps.IsEmpty) throw new InvalidDataException("Invalid minimap list.");
        if (maps.IsEmpty) return;
        var ids = new HashSet<Guid>();
        var links = new HashSet<Guid>();
        foreach (var landmark in Landmarks)
        {
            token.ThrowIfCancellationRequested();
            links.Add(landmark.Id);
        }
        LandmarkRoute? route = null;
        foreach (var map in maps)
        {
            token.ThrowIfCancellationRequested();
            if (map == null || map.Id == Guid.Empty || !ids.Add(map.Id) ||
                (map.LandmarkId == null) == (map.Visit == null) ||
                (map.LandmarkId is Guid id && !links.Contains(id)))
                throw new InvalidDataException("Invalid minimap identity or anchor.");
            try { map.ValidateSettings(); }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid minimap settings.", error); }
            if (map.Visit is { } visit)
            {
                route ??= PrepareLandmarkRoute(token);
                route.ValidateOccurrence(this, visit);
            }
        }
        Minimaps = maps;
    }
}
