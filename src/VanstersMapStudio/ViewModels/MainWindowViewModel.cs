using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class MainWindowViewModel(
    IProjectStorage storage,
    IPreviewService preview,
    IExportService export,
    ISettingsStore settings,
    IVideoToolProbe videoTools) : ObservableObject
{
    public Task LoadSettingsAsync() => settings.LoadAsync();
    public string? SettingsWarning => settings.Warning;
    public SettingsViewModel CreateSettingsEditor() => new(settings, videoTools);

    private AdventureProject? _project;
    public AdventureProject? Project { get => _project; private set => SetProperty(ref _project, value); }

    private string? _activityName;
    public string? ActivityName { get => _activityName; private set => SetProperty(ref _activityName, value); }

    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);
    private SavedProjectFile? _saved;
    private string _saveStatus = "Unsaved project";
    private bool _isSaving;
    private bool _saveFailed;
    public bool IsSaving { get => _isSaving; private set => SetProperty(ref _isSaving, value); }
    public bool HasUnsavedProject => Project != null && (_saved == null || _saveFailed);
    public string? ProjectPath => _saved?.Path;
    public string SaveStatus { get => _saveStatus; private set => SetProperty(ref _saveStatus, value); }

    public async Task<bool> SaveProjectAsync(string destination, CancellationToken token = default)
    {
        if (Project == null || IsSaving)
            return false;

        IsSaving = true;
        SaveStatus = "Saving project…";
        try
        {
            _saved = await storage.SaveAsync(Project, destination, new ResourceLimits(settings.Current), _saved, token);
            _saveFailed = false;
            SaveStatus = $"Saved to {_saved.Path}";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _saveFailed = true;
            SaveStatus = "Save cancelled. Project remains open.";
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or ArgumentException or JsonException or NotSupportedException)
        {
            _saveFailed = true;
            SaveStatus = error switch
            {
                FutureProjectVersionException future => future.Message,
                IOException { HResult: DiskFull or HandleDiskFull } =>
                    "Save failed. Free up disk space in the project folder and try again.",
                UnauthorizedAccessException => "Save failed. Check write permissions for the project folder and file.",
                InvalidDataException or JsonException => "Save failed. Check the project data, size limit and managed assets.",
                ArgumentException => "Save failed. Choose a valid .vmsproj filename.",
                _ when _saved == null => "Save failed. Choose an unused filename in a writable project folder and check the assets.",
                _ => "Save failed. Check for external changes, missing assets, file locks or insufficient disk space."
            };
            return false;
        }
        finally { IsSaving = false; }
    }

    public async Task<string> RecoverProjectAsync(string pendingPath, CancellationToken token = default)
    {
        if (IsSaving)
            return "Wait for the current save to finish.";
        IsSaving = true;
        try
        {
            var recovered = await storage.RecoverAsync(pendingPath, new ResourceLimits(settings.Current), token);
            return $"Recovered a separate copy at {recovered.Path}";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return "Recovery cancelled.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or ArgumentException or JsonException or NotSupportedException)
        {
            if (error is FutureProjectVersionException future)
                return $"Recovery failed. {future.Message}";
            return "Recovery failed. Check the pending file, its Assets folder, size limits and folder permissions.";
        }
        finally { IsSaving = false; }
    }

    public bool CreateProject(NewProjectViewModel draft, Func<bool> confirmDiscard)
    {
        if (IsSaving)
            return false;
        var next = draft.Build();
        if (next == null || (HasUnsavedProject && !confirmDiscard()))
            return false;
        _saved = null;
        _saveFailed = false;
        SaveStatus = "Unsaved project";
        Project = next;
        ActivityName = NewProjectViewModel.ActivityNames[next.Activity];
        return true;
    }

    public string Title => "Vansters Map Studio";
    public bool CanOpenProjects => storage.CanOpenProjects;
    public bool CanRenderPreview => preview.CanRenderPreview;
    public bool CanExport => export.CanExport;
}
