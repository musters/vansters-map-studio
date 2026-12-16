using System;
using System.Collections.Immutable;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public enum AdventureActivity { Hiking, Canoeing, RoadTrip }

public sealed class AdventureProject
{
    public string Name { get; }
    public AdventureActivity Activity { get; }
    public string Title { get; }
    public string Region { get; }
    public DateOnly? Date { get; }
    public ImmutableArray<ImmutableArray<Wgs84Point>> RouteSegments { get; } = [];
    public MapSourceRegistry Sources { get; } = new();
    public CommercialUseReviews CommercialUse { get; } = new();
    public ProjectTheme Theme { get; } = ProjectTheme.CreateDefault();

    public AdventureProject(string name, AdventureActivity activity, string title, string region, DateOnly? date = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        if (!Enum.IsDefined(activity))
            throw new ArgumentOutOfRangeException(nameof(activity));

        Name = name.Trim();
        Activity = activity;
        Title = title.Trim();
        Region = region.Trim();
        Date = date;
        if (activity != AdventureActivity.Hiking)
            Theme.SetOverrides(new ThemeOverrides
            {
                Icon = activity == AdventureActivity.Canoeing ? ActivityIcon.Canoe : ActivityIcon.Vehicle
            });
    }
}
