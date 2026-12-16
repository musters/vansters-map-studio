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

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_shell.IsBusy) e.Cancel = true;
    }

    private async void Create(object sender, RoutedEventArgs e)
    {
        var create = _shell.CreateProjectAsync(_draft, MainWindow.Prompt(this));
        if (!create.IsCompleted) IsEnabled = false;
        bool created = await create;
        IsEnabled = true;
        if (created) DialogResult = true;
    }
}
