using System;
using System.Collections.Immutable;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public sealed record PlaceLabel(string Text, Wgs84Point Location);

// Display text can differ from the adventure metadata in the project summary.
public sealed record MapLabels(string Title, string Region, bool ShowTitle, bool ShowRegion,
    int HaloPixels, ImmutableArray<PlaceLabel> Places)
{
    public const int MaxPlaces = 64;
    public const int MaxHalo = 4;
    public const int MaxPlaceLength = 256;
    public const int MaxHeadingLength = 4096;
    public static MapLabels Default(string title, string region) => new(title, region, true, true, 2, []);

    public void Validate(ProjectProjection? projection)
    {
        if (HaloPixels is < 0 or > MaxHalo)
            throw new ArgumentException($"Enter a halo from 0 to {MaxHalo} pixels.");
        if (Places.IsDefault || Places.Length > MaxPlaces)
            throw new ArgumentException($"Use at most {MaxPlaces} place names.");
        CheckText(Title, MaxHeadingLength, "title");
        CheckText(Region, MaxHeadingLength, "region");
        for (int i = 0; i < Places.Length; i++)
        {
            var place = Places[i] ?? throw new ArgumentException($"Enter place {i + 1}.");
            CheckText(place.Text, MaxPlaceLength, $"place {i + 1}");
            try
            {
                if (projection == null) ProjectProjection.SelectGrid([place.Location]);
                else projection.Project(place.Location);
            }
            catch (ArgumentException error)
            {
                throw new ArgumentException($"Place {i + 1} needs longitude and latitude inside the route’s UTM grid.", error);
            }
        }
    }

    private static void CheckText(string text, int limit, string role)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0'))
            throw new ArgumentException($"Enter a {role} with 1–{limit} characters and no nulls.");
    }

    public bool Equals(MapLabels? other) => other != null && Title == other.Title && Region == other.Region &&
        ShowTitle == other.ShowTitle && ShowRegion == other.ShowRegion && HaloPixels == other.HaloPixels &&
        Places.IsDefault == other.Places.IsDefault && Places.AsSpan().SequenceEqual(other.Places.AsSpan());

    public override int GetHashCode() => HashCode.Combine(Title, Region, ShowTitle, ShowRegion, HaloPixels);
}
