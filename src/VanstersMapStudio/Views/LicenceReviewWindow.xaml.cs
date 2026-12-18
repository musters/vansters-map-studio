using System.Windows;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;

namespace VanstersMapStudio.Views;

public partial class LicenceReviewWindow : Window
{
    public ReviewDecision Decision { get; private set; } = ReviewDecision.Cancel;

    private readonly bool _previewOnly;

    public LicenceReviewWindow(LicenceReview review, bool previewOnly = false)
    {
        InitializeComponent();
        DataContext = review;
        _previewOnly = previewOnly;
        if (previewOnly)
        {
            Title = "Reference route preview rights";
            if (review.CanConfirm)
                ReviewMessage.Text = "Review the terms for this GPX. If permission is uncertain, cancel to keep it hidden.";
            HideForExport.Visibility = Visibility.Collapsed;
            ConfirmationText.Text = "I reviewed these terms and have permission to display this GPX locally. Commercial video rights require separate approval.";
            Confirmed.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Confirm local preview permission");
            Approve.Content = "_Show reference";
        }
    }

    public static AttributionManifest? ReviewVisible(Window owner, AdventureProject project,
        AssetCheck selection) =>
        AttributionManifest.Review(project, selection, review =>
        {
            var dialog = new LicenceReviewWindow(review) { Owner = owner };
            return dialog.ShowDialog() == true ? dialog.Decision : ReviewDecision.Cancel;
        });

    private void Exclude(object sender, RoutedEventArgs e)
    {
        Decision = ReviewDecision.HideLayer;
        DialogResult = true;
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (Confirmed.IsChecked != true || !Confirmed.IsEnabled)
            return;
        if (!_previewOnly) Decision = ReviewDecision.ConfirmCommercialVideoRights;
        DialogResult = true;
    }
}
