using System.Windows;
using System.Windows.Media;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Views;

// A sibling of the displayed bitmap. Neither the renderer nor any output
// adapter receives this visual or the viewport's visibility preference.
public sealed class SafeAreaGuides : FrameworkElement
{
    public static readonly DependencyProperty MarginsProperty = DependencyProperty.Register(
        nameof(Margins), typeof(SafeMargins), typeof(SafeAreaGuides),
        new FrameworkPropertyMetadata(SafeMargins.Default, FrameworkPropertyMetadataOptions.AffectsRender));

    public SafeMargins Margins
    {
        get => (SafeMargins)GetValue(MarginsProperty);
        set => SetValue(MarginsProperty, value);
    }

    private static readonly Pen Backing = MakePen(Brushes.Black, 2.5, DashStyles.Solid);
    private static readonly Pen Action = MakePen(Brushes.Gold, 1.25, DashStyles.Solid);
    private static readonly Pen Title = MakePen(Brushes.Cyan, 1.5, DashStyles.Dash);

    private static Pen MakePen(Brush brush, double thickness, DashStyle style)
    {
        var pen = new Pen(brush, thickness) { DashStyle = style };
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        var surface = new ViewportSurface(RenderSize, VisualTreeHelper.GetDpi(this));
        var action = surface.ToRect(Margins.Action(surface.Frame));
        var title = surface.ToRect(Margins.Title(surface.Frame));
        drawingContext.DrawRectangle(null, Backing, action);
        drawingContext.DrawRectangle(null, Action, action);
        if (title != action) drawingContext.DrawRectangle(null, Backing, title);
        drawingContext.DrawRectangle(null, Title, title);
    }
}
