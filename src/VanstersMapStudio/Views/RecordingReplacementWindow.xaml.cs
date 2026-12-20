using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class RecordingReplacementWindow : Window
{
    private RecordingReplacementViewModel Review => (RecordingReplacementViewModel)DataContext;

    public RecordingReplacementWindow(RecordingReplacementViewModel review)
    {
        InitializeComponent();
        DataContext = review;
    }

    private async void Find(object sender, RoutedEventArgs e) => await Review.FindAsync();
    private void Assign(object sender, RoutedEventArgs e) => Review.Assign();
    private void Remove(object sender, RoutedEventArgs e) => Review.Remove();
    private void Reset(object sender, RoutedEventArgs e) => Review.Reset();
    private void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
