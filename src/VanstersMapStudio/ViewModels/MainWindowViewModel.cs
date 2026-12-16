using System;
using System.Collections.Immutable;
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
    IVideoToolProbe videoTools) : ObservableObject, IDisposable
{
    private IDisposable? _writer;
    public bool IsReadOnly => _saved != null && _writer == null;

    public void Dispose()
    {
        _writer?.Dispose();
        _writer = null;
    }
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

    private ImmutableArray<AssetIssue> _assetIssues = [];
    public ImmutableArray<AssetIssue> AssetIssues
    {
        get => _assetIssues;
        private set => SetProperty(ref _assetIssues, value);
    }

    private bool _isOpening;
    public bool IsOpening { get => _isOpening; private set => SetProperty(ref _isOpening, value); }
    public bool IsBusy => IsOpening || IsSaving;
    public string? OpenError { get; private set; }

    public async Task<bool> OpenProjectAsync(string path, Func<bool> confirmDiscard, CancellationToken token = default,
        Func<bool>? confirmReadOnly = null)
    {
        if (IsBusy || !CanOpenProjects)
            return false;
        OpenError = null;
        IsOpening = true;
        IDisposable? reservation = null;
        try
        {
            token.ThrowIfCancellationRequested();
            bool reuse = _writer != null && string.Equals(ProjectPath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            if (!reuse)
                reservation = storage.TryAcquireWriter(path);
            var candidate = await storage.OpenAsync(path, new ResourceLimits(settings.Current), token);
            token.ThrowIfCancellationRequested();
            if (!reuse && reservation == null && confirmReadOnly?.Invoke() != true)
                return false;
            if (HasUnsavedProject && !confirmDiscard())
                return false;
            token.ThrowIfCancellationRequested();

            if (!reuse)
            {
                _writer?.Dispose();
                _writer = reservation;
                reservation = null;
            }
            _saved = candidate.File;
            _saveFailed = false;
            Project = candidate.Project;
            AssetIssues = candidate.AssetIssues;
            ActivityName = NewProjectViewModel.ActivityNames[candidate.Project.Activity];
            SaveStatus = IsReadOnly
                ? $"Read-only snapshot of {candidate.File.Path}. Reopen after the other writer closes to edit."
                : candidate.WasMigrated
                ? $"Opened {candidate.File.Path} in memory. Save to upgrade this version 1 file to version 2."
                : $"Opened {candidate.File.Path}";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or ArgumentException or JsonException or NotSupportedException)
        {
            OpenError = error switch
            {
                FutureProjectVersionException future => future.Message,
                FileNotFoundException or DirectoryNotFoundException => "Project not found. Check its location and try again.",
                UnauthorizedAccessException => "Access denied. Check read permissions for the project file.",
                InvalidDataException invalid => invalid.Message + " Check the project file and resource limits in Settings.",
                JsonException or ArgumentException or NotSupportedException =>
                    "Invalid project data. Choose a complete .vmsproj file or recover an interrupted save from the File menu.",
                _ => "Cannot read this project. Check file locks, folder access and managed asset paths."
            };
            return false;
        }
        finally { reservation?.Dispose(); IsOpening = false; }
    }

    public async Task<bool> SaveProjectAsync(string destination, CancellationToken token = default)
    {
        if (Project == null || IsBusy || IsReadOnly)
            return false;

        IsSaving = true;
        SaveStatus = "Saving project…";
        IDisposable? reservation = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (_saved == null)
            {
                reservation = storage.TryAcquireWriter(destination);
                if (reservation == null)
                {
                    _saveFailed = true;
                    SaveStatus = "Another window is editing this project. Choose an unused filename.";
                    return false;
                }
            }
            _saved = await storage.SaveAsync(Project, destination, new ResourceLimits(settings.Current), _saved, token);
            _writer ??= reservation;
            reservation = null;
            _saveFailed = false;
            AssetIssues = [];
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
                ProjectConflictException conflict => conflict.Message,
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
        finally { reservation?.Dispose(); IsSaving = false; }
    }

    public async Task<string> RecoverProjectAsync(string pendingPath, CancellationToken token = default)
    {
        if (IsBusy)
            return "Wait for the current project operation to finish.";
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
        if (IsBusy)
            return false;
        var next = draft.Build();
        if (next == null || (HasUnsavedProject && !confirmDiscard()))
            return false;
        _writer?.Dispose();
        _writer = null;
        _saved = null;
        _saveFailed = false;
        SaveStatus = "Unsaved project";
        AssetIssues = [];
        Project = next;
        ActivityName = NewProjectViewModel.ActivityNames[next.Activity];
        return true;
    }

    public string Title => "Vansters Map Studio";
    public bool CanOpenProjects => storage.CanOpenProjects;
    public bool CanRenderPreview => preview.CanRenderPreview;
    public bool CanExport => export.CanExport;
}
