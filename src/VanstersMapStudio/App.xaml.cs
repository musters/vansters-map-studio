using System.Windows;
using VanstersMapStudio.Views;

namespace VanstersMapStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var root = CompositionRoot.CreateDefault();
        MainWindow = new MainWindow(root.CreateMainWindowViewModel());
        MainWindow.Show();
    }
}
