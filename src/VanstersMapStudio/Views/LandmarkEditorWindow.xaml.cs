using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class LandmarkEditorWindow : Window
{
    private readonly MapViewportViewModel _viewport;

    public LandmarkEditorWindow(MapViewportViewModel viewport, LandmarkEditorViewModel draft)
    {
        _viewport = viewport;
        InitializeComponent();
        DataContext = draft;
        Loaded += (_, _) => LabelInput.Focus();
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (_viewport.ApplyLandmark((LandmarkEditorViewModel)DataContext)) DialogResult = true;
    }
}
