using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public enum UnsavedChoice { Cancel, Save, Discard }

public sealed record ProjectPrompt(Func<UnsavedChoice> Choose, Func<string?> ChooseDestination,
    Action<string>? ReportFailure = null);

public sealed class MainWindowViewModel(
    IProjectStorage storage,
    IPreviewService preview,
    IExportService export,
    ISettingsStore settings,
    IVideoToolProbe videoTools, IRecordingImporter? importer = null, IDiagnosticLog? diagnostics = null,
    IFrameRenderer? renderer = null, ExportCoordinator? coordinator = null) : ObservableObject, IDisposable
{
    private IDisposable? _writer;
    public bool IsReadOnly => _saved != null && _writer == null;

    private long _revision;
    private AdventureProject.History? _history;
    private long _assetRevision;
    private (long Edit, long Assets)? _savedPosition;
    private (long Edit, long Assets) Position => (_history!.Version, Interlocked.Read(ref _assetRevision));
    public bool CanUndo => !IsBusy && !IsReadOnly && _history is { CanUndo: true, Restoring: false };
    public bool CanRedo => !IsBusy && !IsReadOnly && _history is { CanRedo: true, Restoring: false };

    public void Undo() => MoveHistory(false);
    public void Redo() => MoveHistory(true);

    private void MoveHistory(bool redo)
    {
        if (!(redo ? CanRedo : CanUndo)) return;
        int frame = WorkspacePreview?.IntroFrame ?? 0;
        _history!.Move(redo);
        Interlocked.Increment(ref _revision);
        HasUnsavedProject = Position != _savedPosition;
        SaveStatus = HasUnsavedProject ? "Unsaved changes" : "No unsaved changes";
        RefreshWorkspace(frame);
    }
    private bool _dirty;
    public bool HasUnsavedProject
    {
        get => _dirty;
        private set => SetProperty(ref _dirty, value);
    }

    private void DetachProject()
    {
        if (Project == null) return;
        Project.Theme.Changed -= ThemeEdited;
        Project.LabelsChanged -= ThemeEdited;
        Project.MarginsChanged -= ProjectEdited;
        Project.IntroChanged -= OnIntroChanged;
        Project.LayersChanged -= ProjectEdited;
        Project.RecordingChanged -= RecordingEdited;
        Project.LandmarksChanged -= ProjectEdited;
        Project.MinimapsChanged -= ProjectEdited;
        FontReview?.Dispose();
        FontReview = null;
        Project.Sources.Changed -= AssetEdited;
        Project.CommercialUse.Changed -= AssetEdited;
        Project.AssetRegistered -= AssetEdited;
        Project.IconChanged -= ProjectEdited;
        Project.ProcessingChanged -= OnProcessingChanged;
        _history = null;
    }

    private void Activate(AdventureProject project)
    {
        DetachProject();
        Project = project;
        _history = new(project);
        _savedPosition = _saved == null ? null : Position;
        SegmentCount = project.RouteSegments.Length;
        RouteWarning = DescribeReview(project.Recording?.Review);
        project.Theme.Changed += ThemeEdited;
        project.LabelsChanged += ThemeEdited;
        project.MarginsChanged += ProjectEdited;
        project.IntroChanged += OnIntroChanged;
        DurationEditable = !IsReadOnly;
        ShowOutput(project.Output);
        project.LayersChanged += ProjectEdited;
        project.RecordingChanged += RecordingEdited;
        project.LandmarksChanged += ProjectEdited;
        project.MinimapsChanged += ProjectEdited;
        ReviewFonts(project);
        project.Sources.Changed += AssetEdited;
        project.CommercialUse.Changed += AssetEdited;
        project.AssetRegistered += AssetEdited;
        project.IconChanged += ProjectEdited;
        project.ProcessingChanged += OnProcessingChanged;
        UpdateProcessingSummary();
        HasUnsavedProject = _saved == null;
        RefreshWorkspace(0);
    }

    private ProjectFontReview? _fontReview;
    public ProjectFontReview? FontReview
    {
        get => _fontReview;
        private set => SetProperty(ref _fontReview, value);
    }

    private void ReviewFonts(AdventureProject project)
    {
        var theme = project.Theme.Current;
        if (renderer == null || (FontReview?.Title == theme.TitleFont && FontReview.Label == theme.LabelFont &&
            FontReview.Labels.Title == project.Labels.Title && FontReview.Labels.Region == project.Labels.Region))
            return;
        FontReview?.Dispose();
        FontReview = new ProjectFontReview(renderer, project);
    }

    private void ThemeEdited(object? sender, EventArgs args)
    {
        ReviewFonts(Project!);
        ProjectEdited(sender, args);
    }

    private void AssetEdited(object? sender, EventArgs args)
    {
        if (IsReadOnly) return;
        Interlocked.Increment(ref _assetRevision);
        _history?.DiscardRedo();
        MarkDirty();
    }

    private void ProjectEdited(object? sender, EventArgs args)
    {
        if (IsReadOnly || _history is not { Restoring: false } history) return;
        history.Record();
        MarkDirty();
    }

    private void MarkDirty()
    {
        Interlocked.Increment(ref _revision);
        HasUnsavedProject = true;
        if (!IsSaving)
            SaveStatus = "Unsaved changes";
    }

    public void Dispose()
    {
        WorkspacePreview?.Dispose();
        DetachProject();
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

    public bool DurationEditable { get; private set => SetProperty(ref field, value); }
    public string DurationText { get; set => SetProperty(ref field, value); } = "";
    public string DurationSummary { get; private set => SetProperty(ref field, value); } = "";
    public string? DurationError { get; private set => SetProperty(ref field, value); }
    public ExportPresetViewModel? PresetEditor { get; private set => SetProperty(ref field, value); }
    public string PresetSummary { get; private set => SetProperty(ref field, value); } = "";
    public PhaseEditorViewModel? PhaseEditor { get; private set => SetProperty(ref field, value); }
    public string PhaseSummary { get; private set => SetProperty(ref field, value); } = "";

    public void ChooseIntroLength(bool shortIntro)
    {
        if (Project == null || PhaseEditor == null || IsReadOnly || IsBusy) return;
        const decimal shortSeconds = 10m;
        DurationText = PhaseEditorViewModel.Format(shortIntro ? shortSeconds : IntroTiming.DefaultSeconds);
        PhaseEditor.Custom = false;
    }

    private void OnIntroChanged(object? sender, EventArgs args)
    {
        ShowOutput(Project!.Output);
        ProjectEdited(sender, args);
        if (_history?.Restoring != true && WorkspacePreview is { } preview) RefreshWorkspace(preview.IntroFrame);
    }

    private void ShowOutput(ProjectOutput output)
    {
        var intro = output.Timing;
        var preset = output.Preset;
        PresetEditor = new ExportPresetViewModel(preset);
        PhaseEditor = new PhaseEditorViewModel(output);
        PhaseSummary = PhaseEditorViewModel.Describe(output);
        string control = preset.Control.Mode == RateMode.Quality
            ? $"CRF {preset.Control.Value}" : $"Target {preset.Control.Value} Mb/s";
        PresetSummary = $"Intro {preset.IntroSize.Width}×{preset.IntroSize.Height}  •  {control}  •  " +
            $"Minimap {preset.MinimapWidth}×{preset.MinimapHeight} px";
        DurationText = PhaseEditorViewModel.Format(intro.Seconds);
        DurationError = null;
        string rate = ExportPresetViewModel.Format(intro.RateNumerator, intro.RateDenominator);
        string frames = intro.FrameCount == 1 ? "1 frame, index 0" : $"{intro.FrameCount} frames, indexed 0–{intro.LastFrameIndex}";
        DurationSummary = $"Applied  {DurationText} s at {rate} fps  •  {frames}";
        if (intro.ActualSeconds != intro.Seconds)
            DurationSummary += $"  •  Playback ≈ {intro.ActualSeconds:0.######} s";
    }

    public OutputCheckViewModel CreateOutputCheck()
    {
        var output = Project?.Output ?? throw new InvalidOperationException("Open a project first.");
        var draft = PresetEditor!;
        return new(output, new ResourceLimits(settings.Current), Path.GetDirectoryName(ProjectPath),
            IsReadOnly || IsBusy ? null : (kind, size) =>
            {
                if (kind == Export.OutputKind.MinimapPng)
                {
                    draft.MinimapWidth = size.Width.ToString(CultureInfo.InvariantCulture);
                    draft.MinimapHeight = size.Height.ToString(CultureInfo.InvariantCulture);
                }
                else draft.Resolution = size == ExportPreset.Default.IntroSize ? IntroResolution.HD : IntroResolution.UHD;
            });
    }

    public void ApplyOutput()
    {
        if (Project == null || PresetEditor == null || PhaseEditor == null || IsReadOnly || IsBusy) return;
        try
        {
            decimal seconds = PhaseEditorViewModel.ParseSeconds(DurationText, "intro duration");
            var original = Project.Output;
            Project.SetOutput(seconds, PresetEditor.Build(), PhaseEditor.Build(), PhaseEditor.Easing);
            if (Project.Output == original) ShowOutput(original);
        }
        catch (ArgumentOutOfRangeException)
        {
            DurationError = $"Choose a duration that gives between 1 and {int.MaxValue:N0} frames.";
        }
        catch (ArgumentException error) { DurationError = error.Message; }
    }

    private SavedProjectFile? _saved;
    private string _saveStatus = "Unsaved project";
    private bool _isSaving;
    public bool IsSaving { get => _isSaving; private set => SetProperty(ref _isSaving, value); }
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
    private string? _processingSummary;
    public string? ProcessingSummary
    {
        get => _processingSummary;
        private set => SetProperty(ref _processingSummary, value);
    }

    private void UpdateProcessingSummary()
    {
        if (Project?.Recording is not { } recording)
        {
            ProcessingSummary = null;
            return;
        }
        int hidden = Project.Processing.CollapseRepeatedPositions ? recording.Review.RepeatedPositions : 0;
        string distance = $"Surface distance  •  {recording.Distances.TotalMetres:N2} m";
        if (!recording.Distances.HasTravel)
            distance += "\nNo travel distance. Marker movement needs two distinct positions in the same segment.";
        ProcessingSummary = $"Display points  •  {recording.SampleCount - hidden:N0} of {recording.SampleCount:N0} recorded\n{distance}" +
            $"\n{DescribeTimestamps(recording.Review.Timestamps)}";
    }

    private static string DescribeTimestamps(TimestampReview review)
    {
        if (review.CanUseTime) return "GPS timestamps increase in UTC.";
        const string unavailable = "Time-based progress unavailable.";
        if (review.MissingCount == review.SampleCount)
            return $"{unavailable} The recording has no timestamps.";
        if (review.SampleCount < 2)
            return $"{unavailable} At least two timed samples are needed.";

        static string Location(SampleLocation sample) =>
            $"track {sample.Track}, segment {sample.Segment}, point {sample.Point}";

        string message = unavailable;
        if (review.FirstMissing is { } missing)
            message += $"\nMissing timestamps ({review.MissingCount:N0}). First at {Location(missing)}.";
        if (review.FirstEqual is { } equal)
            message += $"\nRepeated timestamp at {Location(equal)}.";
        if (review.FirstBackward is { } backward)
            message += $"\nTime goes backward at {Location(backward)}.";
        return message;
    }

    private void OnProcessingChanged(object? sender, EventArgs args)
    {
        UpdateProcessingSummary();
        ProjectEdited(sender, args);
        if (_history?.Restoring != true) RefreshWorkspace(WorkspacePreview?.IntroFrame ?? 0);
    }

    public bool CanResetProcessing => !IsBusy && !IsReadOnly && Project?.Recording != null &&
        Project.Processing != RouteProcessingSettings.Original;

    public bool CanCollapsePositions => !IsBusy && !IsReadOnly && Project?.Recording?.Review.RepeatedPositions > 0 &&
        !Project.Processing.CollapseRepeatedPositions;

    public void CollapsePositions()
    {
        if (CanCollapsePositions)
            Project!.SetProcessing(Project.Processing with { CollapseRepeatedPositions = true });
    }

    public void ResetProcessing()
    {
        if (CanResetProcessing) Project!.ResetProcessing();
    }

    private string? _routeWarning;
    public string? RouteWarning { get => _routeWarning; private set => SetProperty(ref _routeWarning, value); }

    private static string? DescribeReview(RouteReview? review)
    {
        if (review == null || (review.FirstEmpty == null && review.FirstJump == null)) return null;
        string message = "Check the recording. All samples were kept.";
        if (review.FirstEmpty is { } empty)
            message += $"\nEmpty segments ({review.EmptySegments:N0}). First at track {empty.Track}, segment {empty.Segment}.";
        if (review.FirstJump is { } jump)
            message += $"\nPossible jumps ({review.SuspiciousJumps:N0}). First at track {jump.Location.Track}, " +
                $"segment {jump.Location.Segment}, points {jump.EndPoint - 1}–{jump.EndPoint}.";
        return message;
    }

    private int _segmentCount;
    public int SegmentCount { get => _segmentCount; private set => SetProperty(ref _segmentCount, value); }
    private bool _isImporting;
    public bool IsImporting { get => _isImporting; private set => SetProperty(ref _isImporting, value); }
    private bool _importingMap;
    private bool _ordering;
    public bool IsBusy => IsOpening || IsSaving || IsImporting || _importingMap || _ordering;
    public bool CanOrderSegments => !IsBusy && !IsReadOnly && Project?.Recording?.Segments.Length > 1;

    public SegmentOrderViewModel CreateSegmentOrder()
    {
        if (!CanOrderSegments) throw new InvalidOperationException("Select a writable multi-segment recording.");
        var project = Project!;
        var recording = project.Recording!;
        WorkspacePreview?.Pause();
        return new(recording, async (order, token) =>
        {
            if (!CanOrderSegments || Project != project || !ReferenceEquals(recording, project.Recording))
                throw new InvalidOperationException("The project changed. Reopen Segment order.");
            _ordering = true;
            try
            {
                await project.ReorderSegmentsAsync(order, token);
                _history!.LimitPreviousRecordings(settings.Current.SampleCount);
            }
            finally { _ordering = false; }
            RefreshWorkspace(WorkspacePreview?.IntroFrame ?? 0);
        });
    }
    public bool CanImport => importer != null && !IsBusy && !IsReadOnly && _saved != null && SegmentCount == 0;

    private void RecordingEdited(object? sender, EventArgs args)
    {
        SegmentCount = Project!.RouteSegments.Length;
        RouteWarning = DescribeReview(Project.Recording?.Review);
        UpdateProcessingSummary();
        ProjectEdited(sender, args);
    }

    public bool CanReplaceRecording => importer != null && !IsBusy && !IsReadOnly && _saved != null &&
        Project?.Recording != null;

    public Task<bool> ImportRecordingAsync(string path, CancellationToken token = default) =>
        ImportAsync(path, null, token);

    public Task<bool> ReplaceRecordingAsync(string path, Func<RecordingReplacementViewModel, Task<bool>> confirm,
        CancellationToken token = default) => ImportAsync(path, confirm, token);

    private async Task<bool> ImportAsync(string path, Func<RecordingReplacementViewModel, Task<bool>>? confirm, CancellationToken token)
    {
        if (Project is not { } project || !(confirm == null ? CanImport : CanReplaceRecording)) return false;
        IsImporting = true;
        string previous = SaveStatus;
        SaveStatus = "Importing recorded GPX…";
        try
        {
            string folder = Path.GetDirectoryName(_saved!.Path)!;
            var limits = new ResourceLimits(settings.Current);
            RecordingReplacement? proposal = null;
            ImmutableArray<VisitDecision> decisions = default;
            var result = confirm == null
                ? await importer!.ImportAsync(path, folder, project.Grid, limits, token)
                : await importer!.ReviewAsync(path, folder, project.Grid, limits, Review, token);
            if (result == null)
            {
                SaveStatus = previous;
                return false;
            }

            // Once the copy commits, late cancellation must not orphan it.
            if (proposal != null)
            {
                project.ReplaceRecording(proposal, decisions, result);
                _history!.LimitPreviousRecordings(settings.Current.SampleCount);
            }
            else
            {
                project.ImportRecording(result);
                _history!.IncludeFirstImport();
                UpdateProcessingSummary();
                SegmentCount = result.Recording.Segments.Length;
                RouteWarning = DescribeReview(result.Recording.Review);
            }

            async Task<bool> Review(RecordedGpx recording)
            {
                proposal = await Task.Run(() => new RecordingReplacement(project, recording, token), token);
                token.ThrowIfCancellationRequested();
                using var review = new RecordingReplacementViewModel(proposal, token);
                if (!await confirm!(review) || !review.CanConfirm || !review.Ready) return false;
                token.ThrowIfCancellationRequested();
                decisions = review.Decisions;
                proposal.Validate(project, decisions);
                return true;
            }

            RefreshWorkspace(0);
            SaveStatus = $"Imported {result.Recording.SampleCount:N0} points in {SegmentCount:N0} segments. Save the project to keep this route.";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SaveStatus = previous;
            return false;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or InvalidOperationException or FormatException or
            OverflowException or System.Xml.XmlException)
        {
            string guidance = error switch
            {
                IOException io when FailureNotice.DiskFull(io) => "Free up space in the project folder and retry the import.",
                InvalidOperationException when confirm != null => "Check the replacement route and review the current links again.",
                InvalidDataException or ResourceCapacityException => error.Message,
                FormatException or OverflowException or System.Xml.XmlException or InvalidOperationException =>
                    "Check the GPX structure, coordinates and timestamps, then retry.",
                ArgumentException => "Check the selected file and the project UTM grid.",
                _ => "Check read access to the GPX and write access and free space in the project folder."
            };
            SaveStatus = await FailureNotice.WithIdAsync(diagnostics, DiagnosticEvent.ImportFailed,
                (confirm == null ? "Import failed. " : "Recording replacement failed. ") + guidance);
            return false;
        }
        finally { IsImporting = false; }
    }
    public string? OpenError { get; private set; }

    public Task<bool> OpenProjectAsync(string path, Func<bool> confirmDiscard, CancellationToken token = default,
        Func<bool>? confirmReadOnly = null) =>
        OpenProjectAsync(path, new ProjectPrompt(
            () => confirmDiscard() ? UnsavedChoice.Discard : UnsavedChoice.Cancel, () => null), token, confirmReadOnly);

    public async Task<bool> OpenProjectAsync(string path, ProjectPrompt prompt, CancellationToken token = default,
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
            bool dirty = HasUnsavedProject;
            if (!await ResolveChangesAsync(prompt, token))
                return false;
            token.ThrowIfCancellationRequested();
            // Saving while reopening the active path invalidates the pre-prompt snapshot.
            if (reuse && dirty && !HasUnsavedProject)
                candidate = await storage.OpenAsync(path, new ResourceLimits(settings.Current), token);
            token.ThrowIfCancellationRequested();

            if (!reuse)
            {
                _writer?.Dispose();
                _writer = reservation;
                reservation = null;
            }
            _saved = candidate.File;
            Activate(candidate.Project);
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
            InvalidDataException or ArgumentException or JsonException or NotSupportedException or
            FormatException or OverflowException or System.Xml.XmlException)
        {
            OpenError = error switch
            {
                FutureProjectVersionException future => future.Message,
                FileNotFoundException or DirectoryNotFoundException => "Project not found. Check its location and try again.",
                UnauthorizedAccessException => "Access denied. Check read permissions for the project file.",
                InvalidDataException invalid => invalid.Message + " Check the project file and resource limits in Settings.",
                JsonException or ArgumentException or NotSupportedException or FormatException or OverflowException or System.Xml.XmlException =>
                    "Invalid project data. Choose a complete .vmsproj file or recover an interrupted save from the File menu.",
                _ => "Cannot read this project. Check file locks, folder access and managed asset paths."
            };
            return false;
        }
        finally { reservation?.Dispose(); IsOpening = false; }
    }

    public Task<bool> ConfirmReplacementAsync(ProjectPrompt prompt) =>
        IsBusy ? Task.FromResult(false) : ResolveChangesAsync(prompt, CancellationToken.None);

    private async Task<bool> ResolveChangesAsync(ProjectPrompt prompt, CancellationToken token)
    {
        if (!HasUnsavedProject) return true;
        switch (prompt.Choose())
        {
            case UnsavedChoice.Discard:
                return true;
            case UnsavedChoice.Save:
                var path = ProjectPath ?? prompt.ChooseDestination();
                if (path == null) return false;
                if (await SaveCoreAsync(path, token) && !HasUnsavedProject) return true;
                if (!token.IsCancellationRequested) prompt.ReportFailure?.Invoke(SaveStatus);
                return false;
            default:
                return false;
        }
    }

    public Task<bool> SaveProjectAsync(string destination, CancellationToken token = default) =>
        IsBusy ? Task.FromResult(false) : SaveCoreAsync(destination, token);

    private async Task<bool> SaveCoreAsync(string destination, CancellationToken token)
    {
        if (Project == null || IsReadOnly)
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
                    HasUnsavedProject = true;
                    SaveStatus = "Another window is editing this project. Choose an unused filename.";
                    return false;
                }
            }
            long snapshot = Interlocked.Read(ref _revision);
            var position = Position;
            _saved = await storage.SaveAsync(Project, destination, new ResourceLimits(settings.Current), _saved, token);
            _savedPosition = position;
            _writer ??= reservation;
            reservation = null;
            HasUnsavedProject = Interlocked.Read(ref _revision) != snapshot;
            // An asset registration can arrive on a worker while the flag is updated.
            if (!HasUnsavedProject && Interlocked.Read(ref _revision) != snapshot)
                HasUnsavedProject = true;
            AssetIssues = [];
            SaveStatus = HasUnsavedProject ? "Newer changes remain unsaved." : $"Saved to {_saved.Path}";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            HasUnsavedProject = true;
            SaveStatus = "Save cancelled. Project remains open.";
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or ArgumentException or JsonException or NotSupportedException or
            FormatException or OverflowException or System.Xml.XmlException)
        {
            HasUnsavedProject = true;
            SaveStatus = error switch
            {
                ProjectConflictException conflict => conflict.Message,
                FutureProjectVersionException future => future.Message,
                IOException io when FailureNotice.DiskFull(io) =>
                    "Save failed. Free up disk space in the project folder and try again.",
                UnauthorizedAccessException => "Save failed. Check write permissions for the project folder and file.",
                InvalidDataException or JsonException or FormatException or OverflowException or System.Xml.XmlException => "Save failed. Check the project data, size limit and managed assets.",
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
            InvalidDataException or ArgumentException or JsonException or NotSupportedException or
            FormatException or OverflowException or System.Xml.XmlException)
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
        return StartNewProject(next);
    }

    public async Task<bool> CreateProjectAsync(NewProjectViewModel draft, ProjectPrompt prompt)
    {
        if (IsBusy) return false;
        var next = draft.Build();
        return next != null && await ConfirmReplacementAsync(prompt) && StartNewProject(next);
    }

    private bool StartNewProject(AdventureProject next)
    {
        _writer?.Dispose();
        _writer = null;
        _saved = null;
        SaveStatus = "Unsaved project";
        AssetIssues = [];
        Activate(next);
        ActivityName = NewProjectViewModel.ActivityNames[next.Activity];
        return true;
    }

    public string Title => "Vansters Map Studio";
    public bool CanOpenProjects => storage.CanOpenProjects;
    public bool CanRenderPreview => preview.CanRenderPreview;
    public bool CanOpenMap => !IsBusy && HasPreviewRoute;
    private bool HasPreviewRoute => CanRenderPreview && renderer != null && SegmentCount > 0 &&
        Project != null && (Project.RecordingAssetId == null || Project.Recording?.Distances.HasTravel == true);

    public MapViewportViewModel? WorkspacePreview { get; private set => SetProperty(ref field, value); }
    public ImmutableArray<ProjectAsset> WorkspaceAssets { get; private set => SetProperty(ref field, value); } = [];
    public string PreviewHint { get; private set => SetProperty(ref field, value); } = "";

    // The detailed map editor owns its own route geometry and native preview.
    // Release the embedded view while editing, then capture the applied settings.
    public void SuspendWorkspace()
    {
        WorkspacePreview?.Dispose();
        WorkspacePreview = null;
    }

    public string? BaseMapSummary { get; private set => SetProperty(ref field, value); }
    public string MapAction { get; private set => SetProperty(ref field, value); } = "Import map…";
    public bool CanManageMap => CanOpenMap && !IsReadOnly && ProjectPath != null;
    public string ReferenceAction { get; private set => SetProperty(ref field, value); } = "Import reference…";
    public string? ReferenceSummary { get; private set => SetProperty(ref field, value); }

    public void ToggleReference(Func<LicenceReview, bool> confirm)
    {
        if (!CanManageMap || Project?.ReferenceTerms is not { } terms) return;
        var layers = Project.Layers;
        if (layers.ReferenceRoute.Visible)
            Project.SetLayers(layers with { ReferenceRoute = new(false, layers.ReferenceRoute.OpacityPercent) });
        else
        {
            WorkspacePreview?.Pause();
            var review = new LicenceReview(new ExportLayer(
                new LayerSource("Official reference route", terms.Source.Id, true), terms.ContentSha256), terms.Source);
            if (Project.ReferencePermission != terms && (!confirm(review) || !review.CanConfirm)) return;
            Project.ShowReference(terms);
        }
        RefreshWorkspace(WorkspacePreview?.IntroFrame ?? 0);
    }

    public void ToggleMap()
    {
        if (!CanManageMap || Project?.BaseMap == null) return;
        var layers = Project.Layers;
        Project.SetLayers(layers with { Terrain = new(!layers.Terrain.Visible, layers.Terrain.OpacityPercent) });
        RefreshWorkspace(WorkspacePreview?.IntroFrame ?? 0);
    }

    private OfflineMapStore MapStore() => new(Project!, Path.GetDirectoryName(ProjectPath!)!, new ResourceLimits(settings.Current));
    private ReferenceRouteStore ReferenceStore() => new(Project!, Path.GetDirectoryName(ProjectPath!)!, new ResourceLimits(settings.Current));

    internal async Task<bool> TryImportMapAsync(MapImportViewModel draft, CancellationToken token)
    {
        draft.Error = "Checking and copying the selected file…";
        try
        {
            await ImportMapAsync(draft, token);
            draft.Error = "";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            draft.Error = "";
            return false;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidDataException
            or IOException or UnauthorizedAccessException or FormatException or NotSupportedException
            or System.Runtime.InteropServices.COMException or OverflowException or OutOfMemoryException
            or System.Xml.XmlException)
        {
            string detail = error switch
            {
                InvalidDataException or ResourceCapacityException or ArgumentException => error.Message,
                IOException io when FailureNotice.DiskFull(io) => "Free up space in the project folder and retry the import.",
                System.Xml.XmlException => "Check the reference GPX structure and try again.",
                _ => "Check the selected files, available memory and project folder permissions."
            };
            draft.Error = await FailureNotice.WithIdAsync(diagnostics, DiagnosticEvent.ImportFailed,
                (draft.IsReference ? "Reference import failed. " : "Map import failed. ") + detail);
            return false;
        }
    }

    public async Task ImportMapAsync(MapImportViewModel draft, CancellationToken token)
    {
        if (!CanManageMap || (draft.IsReference ? Project!.ReferenceAssetId.HasValue : Project!.BaseMap != null))
            throw new InvalidOperationException("Use a saved writable project with a recording and no existing layer of this kind.");
        WorkspacePreview?.Pause();
        _importingMap = true;
        try
        {
            if (draft.IsReference) await draft.ImportReferenceAsync(ReferenceStore(), token);
            else await draft.ImportAsync(MapStore(), token);
            RefreshWorkspace(WorkspacePreview?.IntroFrame ?? 0);
            SaveStatus = draft.IsReference
                ? "Reference GPX imported and hidden. Save the project to keep it. Review the terms before showing it."
                : "Offline map imported. Save the project to keep its placement and source.";
        }
        finally { _importingMap = false; }
    }

    public void RefreshWorkspace(int frame)
    {
        SuspendWorkspace();
        if (Project == null) return;
        MapAction = Project.BaseMap == null ? "Import map…" : Project.Layers.Terrain.Visible ? "Hide map" : "Show map";
        ReferenceAction = Project.ReferenceAssetId == null ? "Import reference…" :
            Project.Layers.ReferenceRoute.Visible ? "Hide reference" :
            Project.ReferencePermission == null ? "Review reference…" : "Show reference";
        ReferenceSummary = Project.ReferenceTerms is { } terms
            ? $"{terms.Source.Provider} · {terms.Source.DatasetVersion}\nReference GPX · {(Project.Layers.ReferenceRoute.Visible ? "Visible" : "Hidden")}"
            : null;
        BaseMapSummary = null;
        if (Project.BaseMap is { } map)
        {
            var source = Project.Sources.Find(Project.Assets[map.AssetId].SourceId)!;
            BaseMapSummary = $"{source.Provider} · {source.DatasetVersion}\nEPSG:{map.Extent.Epsg} · {map.Width}×{map.Height} px\n{source.Attribution}";
        }
        WorkspaceAssets = [.. Project.Assets.Values.OrderBy(a => a.RelativePath, StringComparer.OrdinalIgnoreCase)];
        PreviewHint = SegmentCount > 0 || Project.RecordingAssetId != null
            ? "Check the recording and asset warnings. The map needs two distinct points in one segment."
            : IsReadOnly ? "This read-only project has no recorded route."
            : "Save the project, then import a recorded GPX to preview the route.";
        if (!HasPreviewRoute) return;
        var preview = NewViewport(readOnly: true);
        preview.IntroFrame = frame;
        preview.ShowIntroCamera = true;
        WorkspacePreview = preview;
    }

    // IntroChanged rebuilds the property editors. Protect unapplied drafts in the owner.
    private bool HasPendingOutput()
    {
        var output = Project!.Output;
        try
        {
            return PhaseEditorViewModel.ParseSeconds(DurationText, "intro duration") != output.Timing.Seconds ||
                PhaseEditor!.Build() != output.CustomPhases || PhaseEditor.Easing != output.Easing ||
                PresetEditor!.Build() != output.Preset;
        }
        catch (ArgumentException) { return true; }
    }

    public MapViewportViewModel CreateViewport()
    {
        if (!CanOpenMap) throw new InvalidOperationException("Open a project with a usable route.");
        return NewViewport(IsReadOnly);
    }

    private MapViewportViewModel NewViewport(bool readOnly) => new(Project!, renderer!, readOnly,
        ProjectPath == null ? null : new IconStore(Project!, Path.GetDirectoryName(ProjectPath)!, new ResourceLimits(settings.Current)),
        maps: ProjectPath == null || Project!.BaseMap == null ? null : MapStore(),
        references: ProjectPath == null || Project!.ReferenceAssetId == null ? null : ReferenceStore(), diagnostics: diagnostics)
        {
            EditHistory = readOnly ? null : _history,
            HasPendingOutput = HasPendingOutput,
            OutputLimits = new ResourceLimits(settings.Current),
            ProjectFolder = Path.GetDirectoryName(ProjectPath)
        };

    public bool CanExport => export.CanExport || CanOpenExport;
    public bool CanOpenExport => coordinator != null && CanOpenMap;

    public ExportViewModel CreateExport()
    {
        if (!CanOpenExport) throw new InvalidOperationException("Open a project with a usable route.");
        WorkspacePreview?.Pause();
        // A read-only window must never persist new approvals into its project.
        var project = IsReadOnly ? Project!.CopyForRendering() : Project!;
        return new(project, Path.GetDirectoryName(ProjectPath), WorkspacePreview?.IntroFrame ?? 0, coordinator!, diagnostics);
    }
}
