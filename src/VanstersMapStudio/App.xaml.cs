using System;
using System.Threading.Tasks;
using System.Windows;
using VanstersMapStudio.Core;
using VanstersMapStudio.Views;

namespace VanstersMapStudio;

public partial class App : Application
{
    private static readonly TimeSpan ShutdownLogTimeout = TimeSpan.FromSeconds(1);
    private IDiagnosticLog? _log;
    private Task? _startupLog;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var root = CompositionRoot.CreateDefault();
        _log = root.Diagnostics;
        _startupLog = _log.WriteAsync(DiagnosticEvent.ApplicationStarted);
        MainWindow = new MainWindow(root.CreateMainWindowViewModel());
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            // WPF cannot await OnExit. Limit the final flush after the window closes.
            if (_log != null && _startupLog != null)
                FinishLoggingAsync(_log, _startupLog).Wait(ShutdownLogTimeout);
        }
        finally
        {
            base.OnExit(e);
        }
    }

    private static async Task FinishLoggingAsync(IDiagnosticLog log, Task startup)
    {
        await startup.ConfigureAwait(false);
        await log.WriteAsync(DiagnosticEvent.ApplicationStopped).ConfigureAwait(false);
    }
}
