using System;

namespace VanstersMapStudio.ViewModels;

public sealed record ExportProgressViewModel(ExportReading Reading)
{
    public string CancelLabel => Reading.CancelRequested ? "Canceling…" : "_Cancel";
    public string Frames => Reading.Total switch
    {
        0 => string.Empty,
        1 => $"{Reading.Rendered} of 1 frame rendered",
        _ => $"{Reading.Rendered} of {Reading.Total} frames rendered"
    };

    public string Elapsed => $"Elapsed {Duration(Reading.Elapsed)}";
    public string Remaining => Reading.Remaining is TimeSpan time
        ? $"Estimated remaining {Duration(time)}" : "Estimated remaining —";

    private static string Duration(TimeSpan time) =>
        $"{time.Ticks / TimeSpan.TicksPerHour:00}:{time.Minutes:00}:{time.Seconds:00}";
}
