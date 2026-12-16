using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _model;

    public SettingsWindow(SettingsViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
    }

    private string? ChooseExecutable(string tool)
    {
        var dialog = new OpenFileDialog { Title = $"Select {tool}", Filter = "Executable files (*.exe)|*.exe" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void BrowseEncoder(object sender, RoutedEventArgs e) =>
        _model.FFmpegPath = ChooseExecutable("FFmpeg") ?? _model.FFmpegPath;

    private void BrowseProbe(object sender, RoutedEventArgs e) =>
        _model.FFprobePath = ChooseExecutable("ffprobe") ?? _model.FFprobePath;

    private async void CheckTools(object sender, RoutedEventArgs e) => await _model.CheckToolsAsync();

    protected override void OnClosed(System.EventArgs e)
    {
        _model.CancelCheck();
        base.OnClosed(e);
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        Editor.IsEnabled = false;
        bool saved;
        try
        {
            saved = await _model.SaveAsync(message =>
                MessageBox.Show(this, message, "Increase resource limits", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        }
        finally { Editor.IsEnabled = true; }
        if (saved)
            DialogResult = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!Editor.IsEnabled)
            e.Cancel = true;
    }
}
