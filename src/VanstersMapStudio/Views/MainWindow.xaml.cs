using System;
using System.Threading;
using System.Windows;
using System.Windows.Input;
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
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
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

    public static RoutedUICommand OpenMap { get; } = new("Open map", nameof(OpenMap), typeof(MainWindow));
    private void CanOpenMap(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanOpenMap;

    private void ShowMap(object sender, ExecutedRoutedEventArgs e)
    {
        using var viewport = _model.CreateViewport();
        new MapViewportWindow(viewport) { Owner = this }.ShowDialog();
    }

    public static RoutedUICommand CollapsePositions { get; } = new("Collapse repeated positions", nameof(CollapsePositions), typeof(MainWindow));
    public static RoutedUICommand ResetProcessing { get; } = new("Reset processing", nameof(ResetProcessing), typeof(MainWindow));

    private void CanCollapse(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanCollapsePositions;
    private void CanReset(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanResetProcessing;
    private void Collapse(object sender, ExecutedRoutedEventArgs e) => _model.CollapsePositions();
    private void Reset(object sender, ExecutedRoutedEventArgs e) => _model.ResetProcessing();
    private void ApplyOutput(object sender, RoutedEventArgs e) => _model.ApplyOutput();
    private void ShortIntro(object sender, RoutedEventArgs e) => _model.ChooseIntroLength(shortIntro: true);
    private void StandardIntro(object sender, RoutedEventArgs e) => _model.ChooseIntroLength(shortIntro: false);

    public static RoutedUICommand ImportGpx { get; } = new("Import recorded GPX", nameof(ImportGpx), typeof(MainWindow));
    private CancellationTokenSource? _importing;

    private void CanImportRecording(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.CanImport;

    private void CancelImport(object sender, RoutedEventArgs e) => _importing?.Cancel();

    private async void ImportRecording(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import your own recorded track", Filter = "GPS Exchange Format (*.gpx)|*.gpx"
        };
        if (dialog.ShowDialog(this) != true) return;
        using var cancellation = new CancellationTokenSource();
        _importing = cancellation;
        try
        {
            var import = _model.ImportRecordingAsync(dialog.FileName, cancellation.Token);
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

    private void NewProject(object sender, RoutedEventArgs e)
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
}
