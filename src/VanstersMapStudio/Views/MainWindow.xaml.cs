using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _model;
    private bool _settingsLoaded;

    public MainWindow(MainWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        // XAML buttons query their routed commands during initialization.
        _model = viewModel;
        InitializeComponent();
        DataContext = _model;
        _model.PropertyChanged += WorkspaceChanged;
        DpiChanged += (_, _) => ResizePreview();
    }

    private MapViewportViewModel? _preview;

    private void WorkspaceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(_model.WorkspacePreview)) return;
        if (WorkspaceSurface.IsLoaded) AttachPreview();
    }

    private void PreviewLoaded(object sender, RoutedEventArgs e) => AttachPreview();
    private void PreviewResized(object sender, SizeChangedEventArgs e) => ResizePreview();

    private async void AttachPreview()
    {
        if (ReferenceEquals(_preview, _model.WorkspacePreview)) return;
        DetachPreview();
        _preview = _model.WorkspacePreview;
        if (_preview == null) return;
        _preview.PropertyChanged += PlaybackChanged;
        ResizePreview();
        await _preview.LoadAsync();
    }

    private void DetachPreview()
    {
        if (_preview == null) return;
        CompositionTarget.Rendering -= DisplayFrame;
        _preview.PropertyChanged -= PlaybackChanged;
        _preview = null;
    }

    private void ResizePreview()
    {
        var size = WorkspaceSurface.RenderSize;
        if (_preview == null || size.Width <= 0 || size.Height <= 0) return;
        var surface = new ViewportSurface(size, VisualTreeHelper.GetDpi(WorkspaceSurface));
        _ = _preview.ResizeAsync(surface.Frame);
    }

    private void PlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MapViewportViewModel.IsPlaying)) return;
        if (_preview?.IsPlaying == true) CompositionTarget.Rendering += DisplayFrame;
        else CompositionTarget.Rendering -= DisplayFrame;
    }

    private void DisplayFrame(object? sender, EventArgs e) => _ = _preview?.AdvancePlaybackAsync();
    private void PlayPreview(object sender, RoutedEventArgs e)
    {
        if (_preview?.IsPlaying == true) _preview.Pause();
        else _preview?.Play();
    }
    private void StopPreview(object sender, RoutedEventArgs e) => _preview?.Stop();
    private void PreviousFrame(object sender, RoutedEventArgs e) => _preview?.StepBack();
    private void NextFrame(object sender, RoutedEventArgs e) => _preview?.StepForward();

    private void SwitchPane(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F6 || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift) ||
            !Workspace.IsVisible) return;
        FrameworkElement[] regions = [Explorer, MapButton, TimelinePanel, Inspector];
        FrameworkElement[] targets = [DetailsButton, MapButton, WorkspaceSlider, DetailsHeading];
        int current = Array.FindIndex(regions, pane => pane.IsKeyboardFocusWithin);
        foreach (int index in PaneOrder(current, targets.Length, Keyboard.Modifiers == ModifierKeys.Shift))
        {
            var target = targets[index];
            if (!target.IsVisible || !target.IsEnabled || !target.Focus()) continue;
            target.BringIntoView();
            e.Handled = true;
            return;
        }
    }

    internal static System.Collections.Generic.IEnumerable<int> PaneOrder(int current, int count, bool reverse)
    {
        if (current < 0) current = reverse ? 0 : count - 1;
        for (int step = 0; step < count; step++)
        {
            current = (current + (reverse ? count - 1 : 1)) % count;
            yield return current;
        }
    }

    private static void GoTo(FrameworkElement target)
    {
        target.Focus();
        target.BringIntoView();
    }

    private void ShowDetails(object sender, RoutedEventArgs e)
    {
        GoTo(DetailsHeading);
        Inspector.ScrollToTop();
    }
    private void ShowRoute(object sender, RoutedEventArgs e) => GoTo(ProjectRoute);
    private void ShowIntro(object sender, RoutedEventArgs e) => GoTo(DurationInput.IsEnabled ? DurationInput : CheckSizeButton);
    private void ShowFonts(object sender, RoutedEventArgs e)
    {
        FontPanel.IsExpanded = true;
        FontPanel.UpdateLayout();
        GoTo(FontDetails);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (NewProjectButton.IsVisible && !IsKeyboardFocusWithin) NewProjectButton.Focus();
        await _model.LoadSettingsAsync();
        if (!IsLoaded)
            return;

        _settingsLoaded = true;
        SettingsMenu.IsEnabled = true;
        RecoverMenu.IsEnabled = true;
        CommandManager.InvalidateRequerySuggested();
        if (_model.SettingsWarning is string warning)
            MessageBox.Show(this, warning, "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public static RoutedUICommand ExportMedia { get; } = new("Export", nameof(ExportMedia), typeof(MainWindow),
        new InputGestureCollection { new KeyGesture(Key.E, ModifierKeys.Control | ModifierKeys.Shift) });
    private void CanOpenExport(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanOpenExport;

    private void ShowExport(object sender, ExecutedRoutedEventArgs e) =>
        new ExportWindow(_model.CreateExport()) { Owner = this }.ShowDialog();

    public static RoutedUICommand OpenMap { get; } = new("Open map", nameof(OpenMap), typeof(MainWindow));
    private void CanUndo(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanUndo;
    private void CanRedo(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanRedo;
    private void Undo(object sender, ExecutedRoutedEventArgs e) => _model.Undo();
    private void Redo(object sender, ExecutedRoutedEventArgs e) => _model.Redo();
    private void CanOpenMap(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanOpenMap;

    private void ShowMap(object sender, ExecutedRoutedEventArgs e)
    {
        int frame = _model.WorkspacePreview?.IntroFrame ?? 0;
        _model.SuspendWorkspace();
        try
        {
            using var viewport = _model.CreateViewport();
            viewport.IntroFrame = frame;
            new MapViewportWindow(viewport) { Owner = this }.ShowDialog();
            frame = viewport.IntroFrame;
        }
        finally { _model.RefreshWorkspace(frame); }
    }

    public static RoutedUICommand CollapsePositions { get; } = new("Collapse repeated positions", nameof(CollapsePositions), typeof(MainWindow));
    public static RoutedUICommand OrderSegments { get; } = new("Segment order", nameof(OrderSegments), typeof(MainWindow));
    private void CanOrder(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanOrderSegments;
    private void Order(object sender, ExecutedRoutedEventArgs e) =>
        new SegmentOrderWindow(_model.CreateSegmentOrder()) { Owner = this }.ShowDialog();

    public static RoutedUICommand ResetProcessing { get; } = new("Reset processing", nameof(ResetProcessing), typeof(MainWindow));

    private void CanCollapse(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanCollapsePositions;
    private void CanReset(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanResetProcessing;
    private void Collapse(object sender, ExecutedRoutedEventArgs e) => _model.CollapsePositions();
    private void Reset(object sender, ExecutedRoutedEventArgs e) => _model.ResetProcessing();
    private void CheckOutputSize(object sender, RoutedEventArgs e) =>
        new OutputCheckWindow(_model.CreateOutputCheck()) { Owner = this }.ShowDialog();

    private void ApplyOutput(object sender, RoutedEventArgs e) => _model.ApplyOutput();
    private void ShortIntro(object sender, RoutedEventArgs e) => _model.ChooseIntroLength(shortIntro: true);
    private void StandardIntro(object sender, RoutedEventArgs e) => _model.ChooseIntroLength(shortIntro: false);

    public static RoutedUICommand ManageReference { get; } = new("Reference GPX", nameof(ManageReference), typeof(MainWindow));
    private void ManageReferenceRoute(object sender, ExecutedRoutedEventArgs e)
    {
        if (_model.Project?.ReferenceAssetId != null)
        {
            _model.ToggleReference(review =>
                new LicenceReviewWindow(review, previewOnly: true) { Owner = this }.ShowDialog() == true);
            return;
        }
        _preview?.Pause();
        var dialog = new OpenFileDialog { Title = "Choose an official reference route", Filter = "GPX track or route|*.gpx" };
        if (dialog.ShowDialog(this) != true) return;
        var draft = new MapImportViewModel(dialog.FileName, _preview?.MapEpsg, reference: true);
        new MapImportWindow(_model, draft) { Owner = this }.ShowDialog();
        CommandManager.InvalidateRequerySuggested();
    }

    public static RoutedUICommand ManageMap { get; } = new("Offline map", nameof(ManageMap), typeof(MainWindow));
    private void CanManageMap(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanManageMap;

    private void ManageOfflineMap(object sender, ExecutedRoutedEventArgs e)
    {
        if (_model.Project?.BaseMap != null)
        {
            _model.ToggleMap();
            return;
        }
        _preview?.Pause();
        var dialog = new OpenFileDialog { Title = "Choose a georeferenced map", Filter = "North-up PNG|*.png" };
        if (dialog.ShowDialog(this) != true) return;
        new MapImportWindow(_model, new MapImportViewModel(dialog.FileName, _preview?.MapEpsg)) { Owner = this }.ShowDialog();
        CommandManager.InvalidateRequerySuggested();
    }

    public static RoutedUICommand ImportGpx { get; } = new("Import recorded GPX", nameof(ImportGpx), typeof(MainWindow));
    public static RoutedUICommand ReplaceGpx { get; } = new("Replace recorded GPX", nameof(ReplaceGpx), typeof(MainWindow));
    private CancellationTokenSource? _importing;

    private void CanReplaceRecording(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanReplaceRecording;

    private void CanImportRecording(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanImport;

    private void CancelImport(object sender, RoutedEventArgs e) => _importing?.Cancel();

    private async void ImportRecording(object sender, ExecutedRoutedEventArgs e)
    {
        bool replace = e.Command == ReplaceGpx;
        var dialog = new OpenFileDialog
        {
            Title = replace ? "Choose your replacement recording" : "Import your own recorded track", Filter = "GPS Exchange Format (*.gpx)|*.gpx"
        };
        if (dialog.ShowDialog(this) != true) return;
        using var cancellation = new CancellationTokenSource();
        _importing = cancellation;
        try
        {
            var import = replace
                ? _model.ReplaceRecordingAsync(dialog.FileName, review =>
                    System.Threading.Tasks.Task.FromResult(new RecordingReplacementWindow(review) { Owner = this }.ShowDialog() == true),
                    cancellation.Token)
                : _model.ImportRecordingAsync(dialog.FileName, cancellation.Token);
            CommandManager.InvalidateRequerySuggested();
            await import;
        }
        finally
        {
            _importing = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private CancellationTokenSource? _opening;

    private void CanOpenProject(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanOpenProjects && !_model.IsBusy;

    private void CancelOpen(object sender, RoutedEventArgs e) => _opening?.Cancel();

    private async void OpenProject(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open adventure project",
            Filter = "Vansters Map Studio project (*.vmsproj)|*.vmsproj"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        using var cancellation = new CancellationTokenSource();
        _opening = cancellation;
        try
        {
            var open = _model.OpenProjectAsync(dialog.FileName, Prompt(this),
                cancellation.Token, () =>
                    MessageBox.Show(this, "Another window is editing this project. Open a read-only snapshot?",
                        "Project in use", MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) == MessageBoxResult.Yes);
            CommandManager.InvalidateRequerySuggested();
            if (!await open && _model.OpenError is string message)
                MessageBox.Show(this, message, "Open project", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _opening = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async void RecoverProject(object sender, RoutedEventArgs e)
    {
        if (_model.IsBusy)
            return;
        var dialog = new OpenFileDialog
        {
            Title = "Recover a pending save as a separate project file",
            Filter = "Interrupted project saves (*.vmsproj.*.pending)|*.vmsproj.*.pending"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        string message = await _model.RecoverProjectAsync(dialog.FileName);
        MessageBox.Show(this, message, "Recover interrupted save", MessageBoxButton.OK);
    }

    private void CanCreateProject(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = !_model.IsBusy;

    private void CreateProject(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_model.IsBusy)
            new NewProjectWindow(_model) { Owner = this }.ShowDialog();
    }

    private void CanSaveProject(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.Project != null && !_model.IsReadOnly && !_model.IsBusy;

    internal static ProjectPrompt Prompt(Window owner) => new(
        () => MessageBox.Show(owner,
            "Save changes to the current project before continuing?\n\nYes saves changes. No discards them. Cancel keeps the project open.",
            "Unsaved changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) switch
        {
            MessageBoxResult.Yes => UnsavedChoice.Save,
            MessageBoxResult.No => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel
        }, () => ChooseDestination(owner),
        message => MessageBox.Show(owner, message, "Save project", MessageBoxButton.OK, MessageBoxImage.Warning));

    private static string? ChooseDestination(Window owner)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save a new project file",
            Filter = "Vansters Map Studio project (*.vmsproj)|*.vmsproj",
            AddExtension = true, DefaultExt = ".vmsproj", OverwritePrompt = false
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    private async void SaveProject(object sender, ExecutedRoutedEventArgs e)
    {
        var path = _model.ProjectPath ?? ChooseDestination(this);
        if (path == null) return;

        var save = _model.SaveProjectAsync(path);
        CommandManager.InvalidateRequerySuggested();
        await save;
        CommandManager.InvalidateRequerySuggested();
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.PropertyChanged -= WorkspaceChanged;
        DetachPreview();
        _model.Dispose();
        base.OnClosed(e);
    }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_model.IsBusy)
            e.Cancel = true;
        if (e.Cancel || !IsLoaded || !_model.HasUnsavedProject) return;

        // WPF closing is synchronous. Defer a second close only for an asynchronous save.
        e.Cancel = true;
        var decision = _model.ConfirmReplacementAsync(Prompt(this));
        if (decision.IsCompletedSuccessfully)
            e.Cancel = !await decision;
        else if (await decision && IsLoaded && !_model.HasUnsavedProject)
            Close();
    }

    private void OpenSettings(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_model.CreateSettingsEditor()) { Owner = this }.ShowDialog();

    private void ExitApplication(object sender, RoutedEventArgs e) => Close();
}
