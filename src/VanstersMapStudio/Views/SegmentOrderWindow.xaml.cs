using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class SegmentOrderWindow : Window
{
    private readonly SegmentOrderViewModel _model;
    private CancellationTokenSource? _pending;

    public SegmentOrderWindow(SegmentOrderViewModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = model;
        Select(0);
    }

    private void Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Segments.SelectedIndex >= 0)
            Status.Text = $"Playback position {Segments.SelectedIndex + 1} of {_model.Rows.Count}";
    }

    private void Select(int index)
    {
        if (index < 0) return;
        Segments.SelectedIndex = index;
        Segments.ScrollIntoView(Segments.SelectedItem);
        Segments.Focus();
    }

    private void Up(object sender, RoutedEventArgs e) => Select(_model.Move(Segments.SelectedIndex, -1));
    private void Down(object sender, RoutedEventArgs e) => Select(_model.Move(Segments.SelectedIndex, 1));
    private void Restore(object sender, RoutedEventArgs e) => Select(_model.Restore(Segments.SelectedIndex));

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_pending != null)
        {
            e.Cancel = true;
            _pending.Cancel();
        }
        base.OnClosing(e);
    }

    private async void Apply(object sender, RoutedEventArgs e)
    {
        using var pending = new CancellationTokenSource();
        _pending = pending;
        Actions.IsEnabled = Segments.IsEnabled = ApplyButton.IsEnabled = false;
        Status.Text = "Updating distances and saved visits…";
        bool applied = false;
        try
        {
            await _model.ApplyAsync(pending.Token);
            applied = true;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Status.Text = error.Message;
            return;
        }
        finally
        {
            _pending = null;
            Actions.IsEnabled = Segments.IsEnabled = ApplyButton.IsEnabled = true;
        }
        DialogResult = applied;
    }
}
