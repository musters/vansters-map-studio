using System;
using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class PngExportWindow : Window
{
    private readonly PngExportViewModel _model;

    public PngExportWindow(PngExportViewModel model)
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
        if (!_model.Ready) return;
        string? path = _model.Selected.IsSequence ? PickParent() : PickStill();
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

    private string? PickStill()
    {
        var picker = new SaveFileDialog
        {
            Title = "Export PNG", Filter = "PNG image (*.png)|*.png", DefaultExt = ".png",
            AddExtension = true, OverwritePrompt = false,
            FileName = _model.Selected.IsIntro ? "Intro.png" : "Minimap.png"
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
            "Check PNG size", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_model.Ready) return;
        e.Cancel = true;
        _model.Progress?.RequestCancel();
    }
}
