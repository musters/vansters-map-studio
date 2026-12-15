using System;
using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        DataContext = viewModel;
    }
}
