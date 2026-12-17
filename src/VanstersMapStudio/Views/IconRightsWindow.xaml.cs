using System.Windows;

namespace VanstersMapStudio.Views;

public partial class IconRightsWindow : Window
{
    public IconRightsWindow() => InitializeComponent();

    public IconRights Rights => new(Original.IsChecked == true, Creator.Text, Licence.Text, Credit.Text, Permitted.Text);

    private void Accept(object sender, RoutedEventArgs e)
    {
        foreach (var field in new[] { Creator, Licence, Credit, Permitted })
            if (string.IsNullOrWhiteSpace(field.Text))
            {
                field.Focus();
                return;
            }
        DialogResult = true;
    }
}
