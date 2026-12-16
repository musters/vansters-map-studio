using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _store;
    private string _ffmpeg;
    private string _ffprobe;
    private string? _message;

    private readonly IVideoToolProbe _tools;
    private CancellationTokenSource? _check;
    private string? _toolMessage;
    private bool _canCheck = true;

    public SettingsViewModel(ISettingsStore store, IVideoToolProbe tools)
    {
        _tools = tools;
        _store = store;
        _message = store.Warning;
        var current = store.Current;
        _ffmpeg = current.FFmpegPath;
        _ffprobe = current.FFprobePath;
        ProjectMiB = current.ProjectMiB.ToString(CultureInfo.InvariantCulture);
        GpxMiB = current.GpxMiB.ToString(CultureInfo.InvariantCulture);
        SampleCount = current.SampleCount.ToString(CultureInfo.InvariantCulture);
        RasterMiB = current.RasterMiB.ToString(CultureInfo.InvariantCulture);
        RasterWidth = current.RasterWidth.ToString(CultureInfo.InvariantCulture);
        RasterHeight = current.RasterHeight.ToString(CultureInfo.InvariantCulture);
        RasterPixels = current.RasterPixels.ToString(CultureInfo.InvariantCulture);
        DecodedImageMiB = current.DecodedImageMiB.ToString(CultureInfo.InvariantCulture);
        CacheMiB = current.CacheMiB.ToString(CultureInfo.InvariantCulture);
    }

    public string FFmpegPath
    {
        get => _ffmpeg;
        set { if (SetProperty(ref _ffmpeg, value)) CancelCheck(); }
    }

    public string FFprobePath
    {
        get => _ffprobe;
        set { if (SetProperty(ref _ffprobe, value)) CancelCheck(); }
    }

    public bool CanCheck { get => _canCheck; private set => SetProperty(ref _canCheck, value); }
    public string? ToolMessage { get => _toolMessage; private set => SetProperty(ref _toolMessage, value); }

    public void CancelCheck()
    {
        _ = _check?.CancelAsync();
        ToolMessage = null;
    }

    public async Task CheckToolsAsync()
    {
        if (!CanCheck)
            return;
        using var check = new CancellationTokenSource();
        _check = check;
        CanCheck = false;
        ToolMessage = "Checking video tools…";
        try
        {
            var result = await _tools.CheckAsync(FFmpegPath.Trim(), FFprobePath.Trim(), check.Token);
            check.Token.ThrowIfCancellationRequested();
            ToolMessage = Describe("FFmpeg", result.FFmpeg, "CPU H.264 encoding available.") +
                Environment.NewLine + Describe("ffprobe", result.FFprobe, "Video inspection available.");
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested) { }
        finally
        {
            _check = null;
            CanCheck = true;
        }
    }

    private static string Describe(string name, VideoToolStatus status, string success) =>
        $"{name} {status.Version}".TrimEnd() + " — " + (status.Problem ?? success);

    public string ProjectMiB { get; set; }
    public string GpxMiB { get; set; }
    public string SampleCount { get; set; }
    public string RasterMiB { get; set; }
    public string RasterWidth { get; set; }
    public string RasterHeight { get; set; }
    public string RasterPixels { get; set; }
    public string DecodedImageMiB { get; set; }
    public string CacheMiB { get; set; }
    public bool CanSave => _store.CanSave;
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public async Task<bool> SaveAsync(Func<string, bool>? confirmIncrease = null)
    {
        if (!CanSave)
            return false;
        static bool Parse(string value, out int number) =>
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        if (!Parse(ProjectMiB, out var projectMiB)
            || !Parse(GpxMiB, out var gpxMiB)
            || !Parse(SampleCount, out var sampleCount)
            || !Parse(RasterMiB, out var rasterMiB)
            || !Parse(RasterWidth, out var rasterWidth)
            || !Parse(RasterHeight, out var rasterHeight)
            || !Parse(RasterPixels, out var rasterPixels)
            || !Parse(DecodedImageMiB, out var decodedImageMiB)
            || !Parse(CacheMiB, out var cacheMiB))
        {
            Message = "Enter whole numbers for all resource limits.";
            return false;
        }

        var proposed = new AppSettings(FFmpegPath.Trim(), FFprobePath.Trim(), decodedImageMiB, cacheMiB,
            projectMiB, gpxMiB, sampleCount, rasterMiB, rasterWidth, rasterHeight, rasterPixels);
        if (proposed.Validate() is string error)
        {
            Message = error;
            return false;
        }

        if (proposed.RaisesLimitsFrom(_store.Current))
        {
            if (new ResourceLimits(proposed).CapacityWarning(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes) is string warning)
            {
                Message = warning;
                return false;
            }
            const string prompt = "Higher limits may increase memory use and slow down processing. Save the increased limits?";
            if (confirmIncrease?.Invoke(prompt) != true)
            {
                Message = "Increased limits were not saved.";
                return false;
            }
        }

        try
        {
            await _store.SaveAsync(proposed);
            Message = null;
            return true;
        }
        catch (ResourceCapacityException ex)
        {
            Message = ex.Message;
            return false;
        }
        catch (SettingsConflictException)
        {
            Message = "Settings changed on disk. Cancel and restart before editing them again.";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "Could not save settings. Check folder permissions, available disk space and file locks.";
            return false;
        }
    }
}
