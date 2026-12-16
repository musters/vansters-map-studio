using System;
using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _model;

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

        SettingsMenu.IsEnabled = true;
        if (_model.SettingsWarning is string warning)
            MessageBox.Show(this, warning, "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void NewProject(object sender, RoutedEventArgs e) =>
        new NewProjectWindow(_model) { Owner = this }.ShowDialog();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && IsLoaded && _model.Project != null)
            e.Cancel = MessageBox.Show(this, "Discard the unsaved project and exit?", "Close project",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
    }

    private void OpenSettings(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_model.CreateSettingsEditor()) { Owner = this }.ShowDialog();
}
