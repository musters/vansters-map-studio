using System;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class PlaceRow
{
    public string Text { get; set; } = "";
    public string Longitude { get; set; } = "";
    public string Latitude { get; set; } = "";
}

public sealed class MapLabelsViewModel : ObservableObject
{
    private const int MinimumSize = 12;
    private const int MaximumSize = 256;
    public bool ShowTitle { get; set; }
    public bool ShowRegion { get; set; }
    public string Title { get; set; }
    public string Region { get; set; }
    public string TitleFamily { get; set; }
    public string LabelFamily { get; set; }
    public string TitleSize { get; set; }
    public string LabelSize { get; set; }
    public string Halo { get; set; }
    public string TitleMargin { get; set; }
    public string ActionMargin { get; set; }
    public ObservableCollection<PlaceRow> Places { get; } = [];
    public PlaceRow? AddPlace()
    {
        if (Places.Count >= MapLabels.MaxPlaces)
        {
            Error = $"Use at most {MapLabels.MaxPlaces} place names.";
            return null;
        }
        Error = null;
        var row = new PlaceRow();
        Places.Add(row);
        return row;
    }

    private string? _error;
    public string? Error { get => _error; internal set => SetProperty(ref _error, value); }

    internal MapLabelsViewModel(MapLabels labels, MapTheme theme, SafeMargins margins)
    {
        ShowTitle = labels.ShowTitle;
        ShowRegion = labels.ShowRegion;
        Title = labels.Title;
        Region = labels.Region;
        TitleFamily = theme.TitleFont.Family;
        LabelFamily = theme.LabelFont.Family;
        TitleSize = theme.TitleFont.SizePixels.ToString(CultureInfo.CurrentCulture);
        LabelSize = theme.LabelFont.SizePixels.ToString(CultureInfo.CurrentCulture);
        Halo = labels.HaloPixels.ToString(CultureInfo.CurrentCulture);
        TitleMargin = margins.TitlePercent.ToString("R", CultureInfo.CurrentCulture);
        ActionMargin = margins.ActionPercent.ToString("R", CultureInfo.CurrentCulture);
        foreach (var place in labels.Places)
            Places.Add(new PlaceRow
            {
                Text = place.Text,
                Longitude = place.Location.Longitude.ToString("R", CultureInfo.CurrentCulture),
                Latitude = place.Location.Latitude.ToString("R", CultureInfo.CurrentCulture)
            });
    }

    internal (MapLabels Labels, ThemeOverrides Overrides, SafeMargins Margins) Build(ProjectTheme theme, ProjectProjection projection)
    {
        if (!double.TryParse(TitleMargin, NumberStyles.Float, CultureInfo.CurrentCulture, out double titleMargin) ||
            !double.TryParse(ActionMargin, NumberStyles.Float, CultureInfo.CurrentCulture, out double actionMargin))
            throw new ArgumentException("Enter numeric percentages for the title and action margins.");
        var margins = new SafeMargins(titleMargin, actionMargin);
        if (!int.TryParse(Halo, out int halo))
            throw new ArgumentException($"Enter a whole number from 0 to {MapLabels.MaxHalo} for the halo.");
        if (Places.Count > MapLabels.MaxPlaces)
            throw new ArgumentException($"Use at most {MapLabels.MaxPlaces} place names.");
        var places = ImmutableArray.CreateBuilder<PlaceLabel>(Places.Count);
        foreach (var row in Places)
        {
            if (!double.TryParse(row.Longitude, NumberStyles.Float, CultureInfo.CurrentCulture, out double longitude) ||
                !double.TryParse(row.Latitude, NumberStyles.Float, CultureInfo.CurrentCulture, out double latitude))
                throw new ArgumentException($"Enter decimal longitude and latitude for place {places.Count + 1}.");
            places.Add(new(row.Text.Trim(), new(longitude, latitude)));
        }
        var labels = new MapLabels(Title.Trim(), Region.Trim(), ShowTitle, ShowRegion, halo, places.MoveToImmutable());
        labels.Validate(projection);

        var titleFont = EditFont(theme.Current.TitleFont, TitleFamily, TitleSize);
        var labelFont = EditFont(theme.Current.LabelFont, LabelFamily, LabelSize);
        return (labels, theme.Overrides with
        {
            TitleFont = titleFont == theme.Current.TitleFont ? theme.Overrides.TitleFont :
                titleFont == theme.Defaults.TitleFont ? null : titleFont,
            LabelFont = labelFont == theme.Current.LabelFont ? theme.Overrides.LabelFont :
                labelFont == theme.Defaults.LabelFont ? null : labelFont
        }, margins);
    }

    private static ThemeFont EditFont(ThemeFont current, string family, string size)
    {
        if (string.IsNullOrWhiteSpace(family) ||
            !float.TryParse(size, NumberStyles.Float, CultureInfo.CurrentCulture, out float pixels) ||
            !float.IsFinite(pixels) || pixels is < MinimumSize or > MaximumSize)
            throw new ArgumentException($"Enter both font families and sizes from {MinimumSize} to {MaximumSize} px.");
        var font = current with { Family = family.Trim(), SizePixels = pixels };
        font.Validate();
        return font;
    }
}
