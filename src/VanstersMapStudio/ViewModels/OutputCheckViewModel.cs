using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class OutputCheckViewModel : ObservableObject
{
    private readonly ProjectOutput _output;
    private readonly ResourceLimits _limits;
    private readonly Action<OutputKind, FrameSize>? _useSize;
    private OutputCapacity _capacity;
    private int _revision;

    public IReadOnlyDictionary<OutputKind, string> Choices { get; }
    public IReadOnlyDictionary<IntroResolution, string> Resolutions { get; }
    public OutputKind Kind { get; set { if (SetProperty(ref field, value)) Update(); } }
    public IntroResolution Resolution { get; set { if (SetProperty(ref field, value)) Update(); } }
    public string Width { get; set { if (SetProperty(ref field, value)) Update(); } }
    public string Height { get; set { if (SetProperty(ref field, value)) Update(); } }
    public string? Folder { get; private set => SetProperty(ref field, value); }
    public bool Minimap { get; private set => SetProperty(ref field, value); }
    public bool CanUseSize { get; private set => SetProperty(ref field, value); }
    public string Summary { get; private set => SetProperty(ref field, value); } = "";
    public string Resources { get; private set => SetProperty(ref field, value); } = "";
    public string Notice { get; private set => SetProperty(ref field, value); } = "";
    public OutputPreflight? Estimate { get; private set; }

    public OutputCheckViewModel(ProjectOutput output, ResourceLimits limits, string? folder,
        Action<OutputKind, FrameSize>? useSize, string? width = null, string? height = null)
    {
        _output = output;
        _limits = limits;
        _useSize = useSize;
        Folder = folder;
        bool specific = width != null || height != null;
        var choices = new Dictionary<OutputKind, string>();
        if (!specific)
        {
            choices.Add(OutputKind.Video, "Intro video · MP4");
            choices.Add(OutputKind.PngSequence, "Intro sequence · PNG");
            choices.Add(OutputKind.IntroPng, "One intro frame · PNG");
        }
        choices.Add(OutputKind.MinimapPng, specific ? "This minimap · PNG" : "New minimap preset · PNG");
        Choices = choices;
        var draft = new ExportPresetViewModel(output.Preset);
        Resolutions = draft.Resolutions;
        Width = width ?? draft.MinimapWidth;
        Height = height ?? draft.MinimapHeight;
        Resolution = draft.Resolution;
        Kind = specific ? OutputKind.MinimapPng : OutputKind.Video;
        Update();
    }

    public async Task RefreshAsync(string? folder)
    {
        int revision = ++_revision;
        Folder = folder;
        _capacity = new(AvailableResources.MemoryBytes(), null);
        Update();
        long? available = await Task.Run(() => AvailableResources.DiskBytes(folder));
        if (revision != _revision) return;
        _capacity = new(AvailableResources.MemoryBytes(), available);
        Update();
    }

    public bool UseSize()
    {
        if (Estimate == null || _useSize == null) return false;
        _useSize(Kind, Estimate.Size);
        return true;
    }

    private void Update()
    {
        Minimap = Kind == OutputKind.MinimapPng;
        Resources = $"Available physical memory · {Space(_capacity.AvailableMemory)}\nFree disk space · {Space(_capacity.AvailableDisk)}";
        try
        {
            var output = _output;
            var preset = output.Preset;
            if (!Minimap && Resolution != preset.Resolution)
            {
                preset = new(Resolution, preset.RateNumerator, preset.RateDenominator, preset.MinimapWidth,
                    preset.MinimapHeight, preset.Control);
                output = new(output.Timing.Seconds, preset, output.CustomPhases, output.Easing);
            }
            FrameSize size = preset.IntroSize;
            if (Minimap)
            {
                if (!int.TryParse(Width, out int w) || !int.TryParse(Height, out int h) || w <= 0 || h <= 0)
                    throw new InvalidDataException("Enter positive whole pixel dimensions.");
                size = new(w, h);
            }
            Estimate = new(output, Kind, size, _limits, _capacity);
            Summary = Describe(Estimate, preset.Control);
            Notice = string.Join("\n", Estimate.Warnings);
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or OverflowException)
        {
            Estimate = null;
            Summary = "";
            Notice = "Blocked · " + error.Message;
        }
        CanUseSize = Estimate != null && _useSize != null;
    }

    private static string Space(long? bytes) => bytes switch
    {
        null => "Unknown",
        < ResourceLimits.BytesPerMiB => $"{bytes:N0} bytes",
        _ => $"{bytes / (decimal)ResourceLimits.BytesPerMiB:N1} MiB"
    };

    private static string Describe(OutputPreflight estimate, VideoRateControl control)
    {
        var size = estimate.Size;
        string timing = estimate.Timing is { } t
            ? $"{ExportPresetViewModel.Format(t.RateNumerator, t.RateDenominator)} fps · {t.FrameCount} frames · " +
                $"{t.Seconds:0.###} s requested · {t.ActualSeconds:0.######} s playback"
            : "Single image";
        string disk = estimate.Kind switch
        {
            OutputKind.Video when estimate.VideoMB is decimal mb =>
                $"Video payload ≈ {mb:N2} MB at {control.Value} Mb/s, excluding container overhead.",
            OutputKind.Video => $"Video size uncertain · quality mode (CRF {control.Value}) depends on scene complexity.",
            OutputKind.PngSequence => $"PNG sequence · {Space(estimate.PngPlanningBytes)} before compression. Actual disk use varies.",
            _ => $"PNG · {Space(estimate.PngPlanningBytes)} before compression. Actual file size varies."
        };
        return $"{size.Width}×{size.Height} px · {timing}\n" +
            $"BGRA · {size.Stride:N0} bytes per row · {Space(estimate.FrameBytes)} per frame\n" +
            $"Working memory ≈ {Space(estimate.WorkingBytes)} ({estimate.Buffers} output {(estimate.Buffers == 1 ? "buffer" : "buffers")} + {OutputPreflight.RenderSurfaces} render surfaces)\n\n{disk}";
    }
}
