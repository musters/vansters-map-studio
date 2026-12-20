using System;
using System.Collections.Generic;
using System.Globalization;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class NewProjectViewModel : ObservableObject
{
    internal static IReadOnlyDictionary<AdventureActivity, string> ActivityNames { get; } =
        new Dictionary<AdventureActivity, string>
        {
            [AdventureActivity.Hiking] = "Hiking",
            [AdventureActivity.Canoeing] = "Canoeing",
            [AdventureActivity.RoadTrip] = "Road trip"
        };

    public IReadOnlyDictionary<AdventureActivity, string> Activities => ActivityNames;
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Region { get; set; } = "";
    public string Date { get; set; } = "";
    public AdventureActivity Activity { get; set; } = AdventureActivity.Hiking;
    private string? _error;
    public string? Error { get => _error; private set => SetProperty(ref _error, value); }

    internal AdventureProject? Build()
    {
        Error = null;
        DateOnly? date = null;
        if (string.IsNullOrWhiteSpace(Name))
            Error = "Enter a project name.";
        else if (string.IsNullOrWhiteSpace(Title))
            Error = "Enter a map title.";
        else if (string.IsNullOrWhiteSpace(Region))
            Error = "Enter a region.";
        else if (!Activities.ContainsKey(Activity))
            Error = "Select an activity.";
        else if (!string.IsNullOrWhiteSpace(Date))
        {
            if (DateOnly.TryParseExact(Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
                date = parsed;
            else
                Error = "Enter a valid date in YYYY-MM-DD format or leave it blank.";
        }
        if (Error != null) return null;
        var candidate = new AdventureProject(Name, Activity, Title, Region, date);
        try { candidate.Labels.Validate(null); }
        catch (ArgumentException error)
        {
            Error = error.Message;
            return null;
        }
        return candidate;
    }
}
