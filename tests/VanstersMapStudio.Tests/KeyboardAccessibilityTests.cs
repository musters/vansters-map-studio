using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class KeyboardAccessibilityTests
{
    [Fact]
    public void PaneCycleWrapsBothWaysAndStartsAtTheNearestEnd()
    {
        Assert.Equal(new[] { 0, 1, 2, 3 }, MainWindow.PaneOrder(-1, 4, false));
        Assert.Equal(new[] { 3, 2, 1, 0 }, MainWindow.PaneOrder(-1, 4, true));
        Assert.Equal(new[] { 3, 0, 1, 2 }, MainWindow.PaneOrder(2, 4, false));
        Assert.Equal(new[] { 0, 3, 2, 1 }, MainWindow.PaneOrder(1, 4, true));
    }

    [Fact]
    public void CompiledControlsExposeNamesGesturesAndFocusCues()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
                var trip = new AdventureProject("Trail", AdventureActivity.Hiking, "Intro", "North")
                {
                    RouteSegments = [[new(-75, 46), new(-74.99, 46)]]
                };
                using var map = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
                var viewport = new MapViewportWindow(map);
                var project = new NewProjectWindow(shell);
                var settings = new SettingsWindow(shell.CreateSettingsEditor());
                var export = new ExportWindow(new ExportViewModel(trip, null, 0,
                    new ExportCoordinator(() => new(), WindowsPng.EncodeAsync)));
                try
                {
                    viewport.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var resources = new ResourceDictionary
                    {
                        Source = new Uri("/VanstersMapStudio;component/Views/KeyboardFocus.xaml", UriKind.Relative)
                    };
                    var style = Assert.IsType<Style>(resources[SystemParameters.FocusVisualStyleKey]);
                    var cue = new Control { Style = style, Width = 160, Height = 30 };
                    cue.ApplyTemplate();
                    var outer = Assert.IsType<Border>(System.Windows.Media.VisualTreeHelper.GetChild(cue, 0));
                    Assert.False(outer.IsHitTestVisible);
                    Assert.NotEqual(outer.BorderBrush, Assert.IsType<Border>(outer.Child).BorderBrush);
                    Assert.Contains(MainWindow.ExportMedia.InputGestures.Cast<KeyGesture>(), gesture =>
                        gesture.Key == Key.E && gesture.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
                    Check(project, "ProjectName", "Project name", true);
                    Check(settings, "Encoder", "FFmpeg executable", true);
                    Check(export, "Choices", "Output", true);
                    Check(viewport, "Longitude", "Longitude");
                    Check(viewport, "Latitude", "Latitude");
                    Check(viewport, "Metres", "Distance from start (m)");
                    Check(viewport, "VisitList", "Visits in route order");
                    Check(viewport, "LandmarkNameInput", "Landmark name");
                    var route = Check(viewport, "Surface", "Route map");
                    Assert.Equal(AutomationControlType.Pane, route.GetAutomationControlType());
                    Assert.Contains("Alt+K", route.GetHelpText());
                }
                finally
                {
                    export.Close();
                    project.Close();
                    viewport.Close();
                    settings.Close();
                }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        Assert.Null(failure);
    }

    private static AutomationPeer Check(Window window, string name, string expected, bool initial = false)
    {
        var field = Assert.IsAssignableFrom<FrameworkElement>(window.FindName(name));
        if (initial) Assert.Same(field, FocusManager.GetFocusedElement(window));
        Assert.True(field.Focusable, $"{name} cannot receive focus.");
        Assert.True(KeyboardNavigation.GetIsTabStop(field), $"{name} is skipped by Tab.");
        var peer = UIElementAutomationPeer.CreatePeerForElement(field);
        Assert.NotNull(peer);
        Assert.Equal(expected, peer.GetName());
        return peer;
    }
}
