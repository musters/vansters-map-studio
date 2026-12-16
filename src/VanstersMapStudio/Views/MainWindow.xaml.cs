using System;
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
        InitializeComponent();
        DataContext = _model = viewModel;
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

    private async void RecoverProject(object sender, RoutedEventArgs e)
    {
        if (_model.IsSaving)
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
        if (!_model.IsSaving)
            new NewProjectWindow(_model) { Owner = this }.ShowDialog();
    }

    private void CanSaveProject(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _settingsLoaded && _model.Project != null && !_model.IsSaving;

    private async void SaveProject(object sender, ExecutedRoutedEventArgs e)
    {
        string? path = _model.ProjectPath;
        if (path == null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save a new project file",
                Filter = "Vansters Map Studio project (*.vmsproj)|*.vmsproj",
                AddExtension = true, DefaultExt = ".vmsproj", OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != true)
                return;
            path = dialog.FileName;
        }

        var save = _model.SaveProjectAsync(path);
        CommandManager.InvalidateRequerySuggested();
        await save;
        CommandManager.InvalidateRequerySuggested();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_model.IsSaving)
            e.Cancel = true;
        if (!e.Cancel && IsLoaded && _model.HasUnsavedProject)
            e.Cancel = MessageBox.Show(this, "Discard the unsaved project and exit?", "Close project",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    private void OpenSettings(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_model.CreateSettingsEditor()) { Owner = this }.ShowDialog();
}
