using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace VanstersMapStudio.Views;

// A plain layout grid has no UI Automation peer for keyboard users.
public sealed class RouteSurface : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new RoutePeer(this);

    private sealed class RoutePeer(RouteSurface owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(RouteSurface);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
    }
}
