using System.Windows;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MinimapEditorWindow : Window
{
    public MinimapEditorWindow(MinimapEditorViewModel editor)
    {
        InitializeComponent();
        DataContext = editor;
        Loaded += async (_, _) =>
        {
            NameInput.Focus();
            await editor.PreviewAsync();
        };
    }

    private async void Refresh(object sender, RoutedEventArgs e) =>
        await ((MinimapEditorViewModel)DataContext).PreviewAsync();

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (((MinimapEditorViewModel)DataContext).Apply()) DialogResult = true;
    }
}
