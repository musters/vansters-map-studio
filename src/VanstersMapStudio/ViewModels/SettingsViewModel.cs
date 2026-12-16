using System;
using System.Globalization;
using System.IO;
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

    public SettingsViewModel(ISettingsStore store)
    {
        _store = store;
        _message = store.Warning;
        var current = store.Current;
        _ffmpeg = current.FFmpegPath;
        _ffprobe = current.FFprobePath;
        DecodedImageMiB = current.DecodedImageMiB.ToString(CultureInfo.InvariantCulture);
        CacheMiB = current.CacheMiB.ToString(CultureInfo.InvariantCulture);
    }

    public string FFmpegPath { get => _ffmpeg; set => SetProperty(ref _ffmpeg, value); }
    public string FFprobePath { get => _ffprobe; set => SetProperty(ref _ffprobe, value); }
    public string DecodedImageMiB { get; set; }
    public string CacheMiB { get; set; }
    public bool CanSave => _store.CanSave;
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public async Task<bool> SaveAsync()
    {
        if (!CanSave)
            return false;
        if (!int.TryParse(DecodedImageMiB, NumberStyles.Integer, CultureInfo.InvariantCulture, out var image)
            || !int.TryParse(CacheMiB, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cache))
        {
            Message = "Enter whole numbers for both memory budgets.";
            return false;
        }

        var proposed = new AppSettings(FFmpegPath.Trim(), FFprobePath.Trim(), image, cache);
        if (proposed.Validate() is string error)
        {
            Message = error;
            return false;
        }

        try
        {
            await _store.SaveAsync(proposed);
            Message = null;
            return true;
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
