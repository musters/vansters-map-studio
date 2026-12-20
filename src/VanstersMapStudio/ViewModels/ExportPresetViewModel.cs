using System;
using System.Collections.Generic;
using System.Globalization;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

// A draft belongs to one activation of the project. Parse only the selected mode.
public sealed class ExportPresetViewModel : ObservableObject
{
    public IReadOnlyDictionary<IntroResolution, string> Resolutions { get; } =
        new Dictionary<IntroResolution, string>
        {
            [IntroResolution.HD] = "HD · 1920 × 1080",
            [IntroResolution.UHD] = "UHD · 3840 × 2160"
        };
    public string[] Rates { get; } = ["24", "25", "30", "50", "60", "24000/1001", "30000/1001", "60000/1001"];
    public RateMode[] Modes { get; } = Enum.GetValues<RateMode>();
    public string[] Bitrates { get; } = ["8", "16", "20", "40", "60"];
    public IntroResolution Resolution { get; set => SetProperty(ref field, value); }
    public string Rate { get; set; }
    public string MinimapWidth { get; set => SetProperty(ref field, value); }
    public string MinimapHeight { get; set => SetProperty(ref field, value); }
    public RateMode Mode { get; set; }
    public string Quality { get; set; }
    public string Bitrate { get; set; }

    internal ExportPresetViewModel(ExportPreset preset)
    {
        Resolution = preset.Resolution;
        Rate = Format(preset.RateNumerator, preset.RateDenominator);
        MinimapWidth = preset.MinimapWidth.ToString(CultureInfo.InvariantCulture);
        MinimapHeight = preset.MinimapHeight.ToString(CultureInfo.InvariantCulture);
        Mode = preset.Control.Mode;
        Quality = (Mode == RateMode.Quality ? preset.Control.Value : VideoRateControl.DefaultQuality)
            .ToString(CultureInfo.InvariantCulture);
        Bitrate = Mode == RateMode.Bitrate ? preset.Control.Value.ToString(CultureInfo.InvariantCulture) : "";
    }

    internal static string Format(int numerator, int denominator) => denominator == 1
        ? numerator.ToString(CultureInfo.InvariantCulture)
        : FormattableString.Invariant($"{numerator}/{denominator}");

    internal ExportPreset Build()
    {
        static int Number(string text, string message) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                ? value : throw new ArgumentException(message);

        const string rateError = "Enter a whole FPS or fraction, for example 30 or 30000/1001.";
        var parts = Rate.Split('/', 3);
        if (parts.Length > 2) throw new ArgumentException(rateError);
        int numerator = Number(parts[0], rateError);
        int denominator = parts.Length == 1 ? 1 : Number(parts[1], rateError);
        int value = Mode == RateMode.Quality
            ? Number(Quality, "Enter a whole quality factor from 0 to 51.")
            : Number(Bitrate, "Enter a positive whole target bitrate in Mb/s.");
        return new ExportPreset(Resolution, numerator, denominator,
            Number(MinimapWidth, "Enter a whole pixel width for the minimap."),
            Number(MinimapHeight, "Enter a whole pixel height for the minimap."),
            new VideoRateControl(Mode, value));
    }
}
