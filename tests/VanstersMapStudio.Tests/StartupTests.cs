using System;
using System.Runtime.InteropServices;
using System.Threading;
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
                var window = new MainWindow();
                try
                {
                    Assert.Equal("Vansters Map Studio", window.Title);
                    Assert.NotNull(window.Content);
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
