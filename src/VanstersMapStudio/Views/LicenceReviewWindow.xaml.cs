using System.Collections.Generic;
using System.Collections.Immutable;
using System.Windows;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.Views;

public partial class LicenceReviewWindow : Window
{
    public ReviewDecision Decision { get; private set; } = ReviewDecision.Cancel;

    public LicenceReviewWindow(LicenceReview review)
    {
        InitializeComponent();
        DataContext = review;
    }

    public static ImmutableArray<ExportLayer>? ReviewVisible(Window owner, AdventureProject project,
        IEnumerable<ExportLayer> layers) =>
        project.CommercialUse.ReviewVisible(project.Sources, layers, review =>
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
        Decision = ReviewDecision.ConfirmCommercialVideoRights;
        DialogResult = true;
    }
}
