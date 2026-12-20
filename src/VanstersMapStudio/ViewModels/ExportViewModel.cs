using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed record ExportChoice(string Description, Guid? MinimapId, Guid? LandmarkId, FrameSize Size,
    OutputKind Kind, string? Problem = null)
{
    public bool IsMap => Kind == OutputKind.MinimapPng;
    public bool IsSequence => Kind == OutputKind.PngSequence;
    public bool IsVideo => Kind == OutputKind.Video;
    public bool IsIntro => Kind == OutputKind.IntroPng;
    public bool IsStill => IsIntro || IsMap;
    public string Action => IsVideo ? "_Export MP4…" : "_Export PNG…";
    public bool Available => Problem == null;
}

public sealed class ExportViewModel : ObservableObject
{
    private readonly AdventureProject _project;
    private readonly string? _folder;
    private readonly ExportCoordinator _coordinator;
    private readonly IDiagnosticLog? _diagnostics;
    public IReadOnlyList<ExportChoice> Choices { get; }
    public string SequenceFolder { get; set; } = "Intro frames";
    public string VideoSummary
    {
        get
        {
            var output = _project.Output;
            var control = output.Preset.Control;
            string mode = control.Mode == RateMode.Quality
                ? $"Quality · CRF {control.Value} · File size varies with the scene."
                : $"Target bitrate · {control.Value} Mb/s · About {control.Value * output.Timing.ActualSeconds / 8m:0.##} MB before container overhead.";
            return $"{IntroSummary} · {output.Timing.ActualSeconds:0.###} s\n{mode}";
        }
    }
    private string IntroSummary
    {
        get
        {
            var timing = _project.Intro;
            var size = _project.Output.Preset.IntroSize;
            string rate = ExportPresetViewModel.Format(timing.RateNumerator, timing.RateDenominator);
            string frames = timing.FrameCount == 1 ? "1 frame" : $"{timing.FrameCount} frames";
            return $"{frames} at {rate} fps · {size.Width} × {size.Height} px";
        }
    }
    public string SequenceSummary
    {
        get
        {
            var intro = _project.Intro;
            int count = intro.FrameCount;
            string first = PngOutputValidator.FrameName(0, count);
            string range = count == 1 ? first : $"{first} through {PngOutputValidator.FrameName(intro.LastFrameIndex, count)}";
            return $"{IntroSummary}\n{range}";
        }
    }
    public string FrameHelp => $"Frame number from 0 to {_project.Intro.LastFrameIndex}. Starts at the timeline selection.";
    public string Frame { get; set; }
    public string Width { get; set => SetProperty(ref field, value); } = "";
    public string Height { get; set => SetProperty(ref field, value); } = "";
    public bool Uhd { get; set; }
    public bool OpaqueWhite { get; set; }
    public bool Ready { get; private set => SetProperty(ref field, value); } = true;
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public ExportProgress? Progress { get; private set => SetProperty(ref field, value); }
    public ExportChoice Selected
    {
        get;
        set
        {
            if (value == null || !SetProperty(ref field, value)) return;
            Width = value.Size.Width.ToString(CultureInfo.CurrentCulture);
            Height = value.Size.Height.ToString(CultureInfo.CurrentCulture);
            Status = "";
            Progress = null;
        }
    } = null!;

    internal ExportViewModel(AdventureProject project, string? folder, int frame, ExportCoordinator coordinator,
        IDiagnosticLog? diagnostics = null)
    {
        _project = project;
        _folder = folder;
        _coordinator = coordinator;
        _diagnostics = diagnostics;
        var preset = project.Output.Preset;
        Frame = frame.ToString(CultureInfo.CurrentCulture);
        Uhd = preset.Resolution == IntroResolution.UHD;
        string? videoProblem = project.Layers.Background != LayerDisplay.Full || project.Theme.Current.Background.A != byte.MaxValue
            ? "In Open map → Layers, enable Background at 100% opacity and choose an opaque color. For transparency, use PNG."
            : coordinator.VideoToolProblem();
        var choices = new List<ExportChoice>
        {
            new("Intro frame", null, null, preset.IntroSize, OutputKind.IntroPng),
            new("Intro PNG sequence", null, null, preset.IntroSize, OutputKind.PngSequence),
            new("Intro MP4 video", null, null, preset.IntroSize, OutputKind.Video, videoProblem)
        };
        foreach (var map in project.Minimaps)
        {
            var visit = project.LinkedLandmark(map)?.Occurrence ?? map.Visit!;
            choices.Add(new($"Minimap · {map.Name} · segment {visit.SegmentIndex + 1} · {visit.DistanceMetres:F2} m",
                map.Id, null, map.Size, OutputKind.MinimapPng));
        }
        foreach (var landmark in project.Landmarks)
        {
            var visit = landmark.Occurrence;
            choices.Add(new($"Landmark · {landmark.Name} · segment {visit.SegmentIndex + 1} · {visit.DistanceMetres:F2} m",
                null, landmark.Id, preset.MinimapSize, OutputKind.MinimapPng));
        }
        Choices = choices;
        Selected = choices[0];
    }

    private ExportRequest Request(string path)
    {
        if (Selected.Problem is string problem) throw new InvalidOperationException(problem);
        if (Selected.IsVideo) return new(OutputKind.Video, path);
        if (Selected.IsSequence)
        {
            string name = SequenceFolder;
            if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("Enter a single folder name without a path or trailing dot.");
            return new(OutputKind.PngSequence, Path.Combine(path, name));
        }
        if (Selected.IsIntro)
        {
            if (!int.TryParse(Frame, out int index) || index < 0 || index > _project.Intro.LastFrameIndex)
                throw new ArgumentException(FrameHelp);
            FrameSize size = Uhd ? new(3840, 2160) : new(1920, 1080);
            return new(OutputKind.IntroPng, path, FrameIndex: index, Still: new(size, OpaqueWhite));
        }
        if (!int.TryParse(Width, out int width) || !int.TryParse(Height, out int height) || width <= 0 || height <= 0)
            throw new ArgumentException("Enter positive whole numbers for width and height.");
        return new(OutputKind.MinimapPng, path, Selected.MinimapId,
            Still: new(new(width, height), OpaqueWhite, Selected.LandmarkId));
    }

    public async Task<bool> ExportAsync(string path, ExportPrompts prompts)
    {
        if (!Ready) return false;
        Ready = false;
        Status = "";
        Progress = null;
        try
        {
            var request = Request(path);
            Progress = new();
            var result = await _coordinator.ExportAsync(_project, _folder ?? Path.GetDirectoryName(request.Destination)!,
                request, prompts, Progress);
            Status = !result.Committed ? "Export stopped. No output was replaced." :
                result.RetainedFolder == null ? $"Saved {request.Destination}" :
                $"Saved {request.Destination}. Check the retained staging folder {result.RetainedFolder}.";
            return result.Committed;
        }
        catch (OperationCanceledException) { Status = "Export canceled."; }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException
            or IOException or UnauthorizedAccessException or COMException or System.ComponentModel.Win32Exception
            or FormatException or OutOfMemoryException or NotSupportedException or OverflowException
            or System.Text.Json.JsonException or System.Xml.XmlException)
        {
            string detail = error switch
            {
                OutputRecoveryException recovery => $"{recovery.Message} {recovery.RecoveryFolder}",
                EncoderException => $"{error.Message} Check FFmpeg with libx264 in Settings and the output folder. You can also export a PNG sequence.",
                InvalidDataException or ResourceCapacityException or ArgumentException or InvalidOperationException => error.Message,
                IOException io when FailureNotice.DiskFull(io) => "Free up space at the export destination or choose another drive.",
                UnauthorizedAccessException => "Choose a writable local folder outside Assets and check its permissions.",
                PathTooLongException => "Choose a shorter output name or a folder closer to the drive root.",
                OutOfMemoryException or OverflowException => "Reduce the output dimensions or duration and check available memory.",
                System.Xml.XmlException => "Check the custom SVG icon or switch to a built-in marker.",
                _ when Selected.IsVideo => "Check the local destination, file locks, free space and video tools in Settings.",
                _ => "Check dimensions, file locks and free space. Use a local destination outside Assets and a dedicated folder for sequences."
            };
            Status = await FailureNotice.WithIdAsync(_diagnostics, DiagnosticEvent.ExportFailed,
                $"Export failed. {detail}");
        }
        finally
        {
            if (Progress?.Read().Stage == ExportStage.Waiting) Progress = null;
            Ready = true;
        }
        return false;
    }
}
