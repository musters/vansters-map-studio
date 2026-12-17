using System;
using System.Collections.Generic;
using System.Globalization;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class PhaseEditorViewModel : ObservableObject
{
    private static readonly IReadOnlyDictionary<TravelEasing, string> EasingNames =
        new Dictionary<TravelEasing, string>
        {
            [TravelEasing.Linear] = "Linear",
            [TravelEasing.EaseIn] = "Ease in",
            [TravelEasing.EaseOut] = "Ease out",
            [TravelEasing.EaseInOut] = "Ease in and out"
        };

    public IReadOnlyDictionary<TravelEasing, string> Easings => EasingNames;
    public TravelEasing Easing { get; set; }
    public bool Custom { get; set => SetProperty(ref field, value); }
    public string Approach { get; set; }
    public string Travel { get; set; }
    public string Hold { get; set; }

    internal PhaseEditorViewModel(ProjectOutput output)
    {
        Easing = output.Easing;
        Custom = output.CustomPhases != null;
        var starts = output.Schedule?.Starts ?? PhaseStarts.Automatic(output.Timing.Seconds);
        Approach = Format(starts.ApproachSeconds);
        Travel = Format(starts.TravelSeconds);
        Hold = Format(starts.HoldSeconds);
    }

    internal static string Format(decimal seconds) => seconds.ToString("0.###", CultureInfo.CurrentCulture);

    internal static decimal ParseSeconds(string input, string name)
    {
        var culture = CultureInfo.CurrentCulture;
        string text = input.Trim();
        string separator = culture.NumberFormat.NumberDecimalSeparator;
        int split = text.IndexOf(separator, StringComparison.Ordinal);
        if ((split >= 0 && text.Length - split - separator.Length > IntroTiming.FractionDigits) ||
            !decimal.TryParse(text, NumberStyles.AllowDecimalPoint, culture, out var seconds) || seconds <= 0)
            throw new ArgumentException($"Enter positive seconds with up to three decimal places for {name}.");
        return seconds;
    }

    internal PhaseStarts? Build() => Custom ? new(ParseSeconds(Approach, "camera approach"),
        ParseSeconds(Travel, "route travel"), ParseSeconds(Hold, "final hold")) : null;

    internal static string Describe(ProjectOutput output)
    {
        if (output.Schedule is not { } schedule)
            return "Intro phases need at least four frames. Increase the duration or frame rate.";
        var starts = schedule.Starts;
        string mode = output.CustomPhases == null ? "Automatic" : "Custom";
        return $"{mode} phases  •  Establish 0  •  Approach {Format(starts.ApproachSeconds)} s" +
            $"  •  Travel {Format(starts.TravelSeconds)} s  •  Hold {Format(starts.HoldSeconds)} s" +
            $"\nStart frames  •  0, {schedule.ApproachFrame}, {schedule.TravelFrame}, {schedule.HoldFrame}" +
            $"  •  Travel easing  {EasingNames[output.Easing]}";
    }
}
