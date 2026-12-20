using System.Threading;
using System.Windows;
using Microsoft.Win32;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MapImportWindow : Window
{
    private readonly MainWindowViewModel _shell;
    private readonly MapImportViewModel _draft;
    private CancellationTokenSource? _pending;

    public MapImportWindow(MainWindowViewModel shell, MapImportViewModel draft)
    {
        InitializeComponent();
        _shell = shell;
        DataContext = _draft = draft;
        Loaded += (_, _) => (draft.IsReference ? ProviderInput : Code).Focus();
        if (draft.IsReference)
        {
            Title = "Import official reference route";
            RasterFields.Visibility = Visibility.Collapsed;
            ReferenceHint.Visibility = Visibility.Visible;
            Permission.Content = "I have permission to copy this GPX into the project.";
        }
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "World files|*.pgw;*.pngw;*.wld|All files|*.*" };
        if (dialog.ShowDialog(this) == true) _draft.WorldPath = dialog.FileName;
    }

    private void ClearWorld(object sender, RoutedEventArgs e) => _draft.WorldPath = "";

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_pending == null) return;
        e.Cancel = true;
        _pending.Cancel();
    }

    private async void Import(object sender, RoutedEventArgs e)
    {
        if (_pending != null) return;
        using var cancellation = new CancellationTokenSource();
        _pending = cancellation;
        Form.IsEnabled = ImportButton.IsEnabled = false;
        try
        {
            if (!await _shell.TryImportMapAsync(_draft, cancellation.Token) && !cancellation.IsCancellationRequested)
                return;
        }
        finally
        {
            _pending = null;
            Form.IsEnabled = ImportButton.IsEnabled = true;
        }
        Close();
    }
}
