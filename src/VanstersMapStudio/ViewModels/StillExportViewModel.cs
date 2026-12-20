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

public sealed record StillChoice(string Description, Guid? MinimapId, Guid? LandmarkId, FrameSize Size)
{
    public bool IsIntro => MinimapId == null && LandmarkId == null;
}

public sealed class StillExportViewModel : ObservableObject
{
    private readonly AdventureProject _project;
    private readonly string? _folder;
    private readonly ExportCoordinator _coordinator;
    public IReadOnlyList<StillChoice> Choices { get; }
    public string FrameHelp => $"Frame number from 0 to {_project.Intro.LastFrameIndex}. Starts at the timeline selection.";
    public string Frame { get; set; }
    public string Width { get; set => SetProperty(ref field, value); } = "";
    public string Height { get; set => SetProperty(ref field, value); } = "";
    public bool Uhd { get; set; }
    public bool OpaqueWhite { get; set; }
    public bool Ready { get; private set => SetProperty(ref field, value); } = true;
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public ExportProgress? Progress { get; private set => SetProperty(ref field, value); }
    public StillChoice Selected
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

    internal StillExportViewModel(AdventureProject project, string? folder, int frame, ExportCoordinator coordinator)
    {
        _project = project;
        _folder = folder;
        _coordinator = coordinator;
        var preset = project.Output.Preset;
        Frame = frame.ToString(CultureInfo.CurrentCulture);
        Uhd = preset.Resolution == IntroResolution.UHD;
        var choices = new List<StillChoice> { new("Intro frame", null, null, preset.IntroSize) };
        foreach (var map in project.Minimaps)
        {
            var visit = project.LinkedLandmark(map)?.Occurrence ?? map.Visit!;
            choices.Add(new($"Minimap · {map.Name} · segment {visit.SegmentIndex + 1} · {visit.DistanceMetres:F2} m",
                map.Id, null, map.Size));
        }
        foreach (var landmark in project.Landmarks)
        {
            var visit = landmark.Occurrence;
            choices.Add(new($"Landmark · {landmark.Name} · segment {visit.SegmentIndex + 1} · {visit.DistanceMetres:F2} m",
                null, landmark.Id, preset.MinimapSize));
        }
        Choices = choices;
        Selected = choices[0];
    }

    private ExportRequest Request(string path)
    {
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
            var result = await _coordinator.ExportAsync(_project, _folder ?? Path.GetDirectoryName(path)!,
                request, prompts, Progress);
            Status = !result.Committed ? "Export stopped. No PNG was replaced." :
                result.RetainedFolder == null ? $"Saved {path}" :
                $"Saved {path}. Check the retained staging folder {result.RetainedFolder}.";
            return result.Committed;
        }
        catch (OperationCanceledException) { Status = "Export canceled."; }
        catch (OutputRecoveryException error) { Status = $"{error.Message} {error.RecoveryFolder}"; }
        catch (Exception error) when (error is InvalidDataException or AttributionException or
            ResourceCapacityException or ArgumentException or InvalidOperationException)
        {
            Status = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            COMException or System.ComponentModel.Win32Exception or FormatException or
            OutOfMemoryException or NotSupportedException or OverflowException or System.Text.Json.JsonException)
        {
            Status = "Could not export the PNG. Check the dimensions, destination, file locks and free space.";
        }
        finally
        {
            if (Progress?.Read().Stage == ExportStage.Waiting) Progress = null;
            Ready = true;
        }
        return false;
    }
}
