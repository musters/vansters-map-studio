using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MapLabelsWindow : Window
{
    private readonly MapViewportViewModel _viewport;
    private readonly MapLabelsViewModel _editor;
    private readonly CancellationTokenSource _lifetime = new();

    public MapLabelsWindow(MapViewportViewModel viewport)
    {
        _viewport = viewport;
        _editor = viewport.CreateLabelEditor();
        InitializeComponent();
        DataContext = _editor;
    }

    private void AddPlace(object sender, RoutedEventArgs e)
    {
        if (!CommitPlace() || _editor.AddPlace() is not { } row) return;
        PlaceGrid.SelectedItem = row;
        PlaceGrid.ScrollIntoView(row);
        PlaceGrid.Focus();
        PlaceGrid.CurrentCell = new DataGridCellInfo(row, PlaceGrid.Columns[0]);
        PlaceGrid.BeginEdit();
    }

    private void RemovePlace(object sender, RoutedEventArgs e)
    {
        if (CommitPlace() && PlaceGrid.SelectedItem is PlaceRow row) _editor.Places.Remove(row);
    }

    private bool CommitPlace() => PlaceGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
        PlaceGrid.CommitEdit(DataGridEditingUnit.Row, true);

    private async void Apply(object sender, RoutedEventArgs e)
    {
        if (!CommitPlace()) return;
        Fields.IsEnabled = ApplyButton.IsEnabled = false;
        var applied = await _viewport.ApplyLabelsAsync(_editor, _lifetime.Token);
        if (!IsLoaded) return;
        if (applied) DialogResult = true;
        else Fields.IsEnabled = ApplyButton.IsEnabled = true;
    }

    private void CancelPending(object? sender, EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
