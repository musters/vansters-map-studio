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
                    var editor = model.CreateSettingsEditor();
                    var dialog = new SettingsWindow(editor);
                    try
                    {
                        dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        Assert.Same(editor, dialog.DataContext);
                        editor.FFmpegPath = editor.FFprobePath = "";
                        var check = Assert.IsType<Button>(dialog.FindName("CheckVideoTools"));
                        check.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                        var status = Assert.IsType<TextBlock>(dialog.FindName("ToolStatus"));
                        Assert.Contains("FFmpeg", status.Text);
                        Assert.Contains("ffprobe", status.Text);
                        var budget = Assert.IsType<TextBox>(dialog.FindName("CacheBudget"));
                        Assert.Equal(editor.CacheMiB, budget.Text);
                        budget.SetCurrentValue(TextBox.TextProperty, "128");
                        Assert.Equal("128", editor.CacheMiB);
                    }
                    finally { dialog.Close(); }
                    Assert.Equal(model.Title, Assert.IsType<TextBlock>(window.FindName("Heading")).Text);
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
