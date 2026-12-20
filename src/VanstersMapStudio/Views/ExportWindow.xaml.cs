using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class ExportWindow : Window
{
    private readonly ExportViewModel _model;

    public ExportWindow(ExportViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        model.PropertyChanged += ShowProgress;
        Closed += (_, _) => model.PropertyChanged -= ShowProgress;
    }

    private void ShowProgress(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(_model.Progress))
            ProgressHost.Content = _model.Progress is { } progress ? new ExportProgressView(progress) : null;
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        if (!_model.Ready || !_model.Selected.Available) return;
        string? path = _model.Selected.IsSequence ? PickParent() : PickFile();
        if (path == null) return;
        await _model.ExportAsync(path, new(Review, ConfirmSize,
            (request, token) => ExportOverwritePrompt.ConfirmAsync(this, request, token)));
        Result.BringIntoView();
    }

    private string? PickParent()
    {
        var picker = new OpenFolderDialog { Title = "Choose a parent folder for the PNG sequence" };
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }

    private string? PickFile()
    {
        bool video = _model.Selected.IsVideo;
        var picker = new SaveFileDialog
        {
            Title = video ? "Export MP4" : "Export PNG",
            Filter = video ? "MP4 video (*.mp4)|*.mp4" : "PNG image (*.png)|*.png",
            DefaultExt = video ? ".mp4" : ".png",
            AddExtension = true, OverwritePrompt = false,
            FileName = video ? "Intro.mp4" : _model.Selected.IsIntro ? "Intro.png" : "Minimap.png"
        };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    private ReviewDecision Review(LicenceReview review)
    {
        var dialog = new LicenceReviewWindow(review) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.Decision : ReviewDecision.Cancel;
    }

    private bool ConfirmSize(OutputPreflight estimate) =>
        MessageBox.Show(this, string.Join(Environment.NewLine, estimate.Warnings) +
            $"\n\n{estimate.Size.Width} × {estimate.Size.Height} px. Continue?",
            "Check output size", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled && !_model.Ready && e.Key == Key.Escape)
        {
            _model.Progress?.RequestCancel();
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_model.Ready) return;
        e.Cancel = true;
        _model.Progress?.RequestCancel();
    }
}
