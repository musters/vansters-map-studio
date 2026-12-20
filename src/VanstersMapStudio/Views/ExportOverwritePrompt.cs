using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using VanstersMapStudio.Export;

namespace VanstersMapStudio.Views;

public static class ExportOverwritePrompt
{
    public static Task<bool> ConfirmAsync(Window owner, OverwriteRequest request, CancellationToken token) =>
        owner.Dispatcher.InvokeAsync(() => MessageBox.Show(owner,
            $"Replace these existing items in {request.Folder}?\n\n{string.Join("\n", request.Names)}" +
            (request.IncludesSequence ? "\n\nThis replaces the entire sequence folder, including older frames." : ""),
            "Replace export", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            == MessageBoxResult.Yes, DispatcherPriority.Normal, token).Task;
}
