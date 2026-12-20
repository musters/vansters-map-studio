using System.Windows;
using Microsoft.Win32;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class OutputCheckWindow : Window
{
    private OutputCheckViewModel Model => (OutputCheckViewModel)DataContext;

    public OutputCheckWindow(OutputCheckViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Loaded += Refresh;
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await Model.RefreshAsync(Model.Folder);

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Check free space in a local folder" };
        if (picker.ShowDialog(this) == true) await Model.RefreshAsync(picker.FolderName);
    }

    private void UseSize(object sender, RoutedEventArgs e)
    {
        if (Model.UseSize()) DialogResult = true;
    }
}
