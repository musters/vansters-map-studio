using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

public class StartupTests
{
    [Fact]
    public void MainWindowLoadsCompiledXamlOnX64()
    {
        Assert.Equal(Architecture.X64, RuntimeInformation.ProcessArchitecture);

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
                var window = new MainWindow(model);
                try
                {
                    // Let WPF process the initial bindings without showing the window.
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal("Vansters Map Studio", window.Title);
                    Assert.Same(model, window.DataContext);
                    Assert.Equal(model.Title, Assert.IsType<TextBlock>(window.Content).Text);
                }
                finally
                {
                    window.Close();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }) { IsBackground = true };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Window initialization timed out.");
        Assert.Null(failure);
    }
}
