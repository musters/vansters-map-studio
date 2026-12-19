using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class DeleteLandmarkWindow : Window
{
    public DeleteLandmarkWindow(LandmarkDeletion review)
    {
        InitializeComponent();
        DataContext = review;
    }

    private void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
