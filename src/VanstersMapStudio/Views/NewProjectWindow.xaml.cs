using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class NewProjectWindow : Window
{
    private readonly MainWindowViewModel _shell;
    private readonly NewProjectViewModel _draft = new();

    public NewProjectWindow(MainWindowViewModel shell)
    {
        InitializeComponent();
        _shell = shell;
        DataContext = _draft;
    }

    private void Create(object sender, RoutedEventArgs e)
    {
        if (_shell.CreateProject(_draft, () => MessageBox.Show(this,
            "Discard the current unsaved project and create this one?", "Replace project",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes))
            DialogResult = true;
    }
}
