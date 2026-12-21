using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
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
                    var mapDraft = new ViewModels.MapImportViewModel("example.png", 32610);
                    var mapDialog = new MapImportWindow(model, mapDraft);
                    try
                    {
                        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        var west = Assert.IsType<TextBox>(mapDialog.FindName("WestInput"));
                        Assert.True(west.IsEnabled);
                        mapDraft.WorldPath = "example.pngw";
                        Assert.False(west.IsEnabled);
                        Assert.IsType<TextBox>(mapDialog.FindName("Code")).Text = "32610";
                        Assert.Equal("32610", mapDraft.Epsg);
                        var permission = Assert.IsType<CheckBox>(mapDialog.FindName("Permission"));
                        Assert.False(permission.IsChecked);
                        permission.IsChecked = true;
                        Assert.True(mapDraft.Approved);
                    }
                    finally { mapDialog.Close(); }
                    var reference = new MapImportWindow(model, new ViewModels.MapImportViewModel("route.gpx", null, reference: true));
                    try
                    {
                        Assert.Equal(System.Windows.Visibility.Collapsed, Assert.IsType<StackPanel>(reference.FindName("RasterFields")).Visibility);
                        Assert.Contains("GPX", Assert.IsType<CheckBox>(reference.FindName("Permission")).Content.ToString());
                    }
                    finally { reference.Close(); }
                    var projectDialog = new NewProjectWindow(model);
                    try
                    {
                        projectDialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        var draft = Assert.IsType<ViewModels.NewProjectViewModel>(projectDialog.DataContext);
                        var activity = Assert.IsType<ComboBox>(projectDialog.FindName("Activity"));
                        Assert.Equal(3, activity.Items.Count);
                        Assert.Equal(Core.AdventureActivity.Hiking, activity.SelectedValue);
                        activity.SetCurrentValue(ComboBox.SelectedValueProperty, Core.AdventureActivity.Canoeing);
                        Assert.Equal(Core.AdventureActivity.Canoeing, draft.Activity);
                        var name = Assert.IsType<TextBox>(projectDialog.FindName("ProjectName"));
                        name.SetCurrentValue(TextBox.TextProperty, "Canoe trip");
                        Assert.Equal("Canoe trip", draft.Name);
                    }
                    finally { projectDialog.Close(); }
                    Assert.Null(model.Project);
                    var source = CommercialUseTests.Sample();
                    var layer = new Core.ExportLayer(new Core.LayerSource("Water", source.Id, true), CommercialUseTests.Digest);
                    var review = new LicenceReviewWindow(new Core.LicenceReview(layer, source));
                    try
                    {
                        review.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        Assert.Equal("Water", Assert.IsType<TextBlock>(review.FindName("LayerName")).Text);
                        var approve = Assert.IsType<Button>(review.FindName("Approve"));
                        Assert.False(approve.IsEnabled);
                        Assert.Equal(Core.ReviewDecision.Cancel, review.Decision);
                        Assert.IsType<CheckBox>(review.FindName("Confirmed")).IsChecked = true;
                        Assert.True(approve.IsEnabled);
                    }
                    finally { review.Close(); }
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
                    var summary = Assert.IsType<StackPanel>(window.FindName("ProjectSummary"));
                    Assert.Equal(System.Windows.Visibility.Collapsed, summary.Visibility);
                    Assert.True(model.CreateProject(new ViewModels.NewProjectViewModel
                    {
                        Name = "Ontario", Title = "Lake loop", Region = "Temagami",
                        Activity = Core.AdventureActivity.RoadTrip, Date = "2026-07-09"
                    }, () => false));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(System.Windows.Visibility.Visible, summary.Visibility);
                    var workspace = Assert.IsType<Grid>(window.FindName("Workspace"));
                    Assert.Equal(System.Windows.Visibility.Visible, workspace.Visibility);
                    var layout = new System.Windows.Size(850, 476);
                    workspace.Measure(layout);
                    workspace.Arrange(new System.Windows.Rect(layout));
                    workspace.UpdateLayout();
                    Assert.True(Assert.IsType<Grid>(window.FindName("WorkspaceSurface")).ActualHeight >= 140);
                    Assert.True(Assert.IsType<ScrollViewer>(window.FindName("Inspector")).ScrollableHeight > 0);
                    foreach (string name in new[] { "ExplorerSplitter", "InspectorSplitter", "TimelineSplitter" })
                    {
                        var divider = Assert.IsType<GridSplitter>(window.FindName(name));
                        Assert.Equal(name == "TimelineSplitter" ? GridResizeDirection.Rows : GridResizeDirection.Columns,
                            divider.ResizeDirection);
                        Assert.Equal(GridResizeBehavior.PreviousAndNext, divider.ResizeBehavior);
                    }
                    Assert.False(Assert.IsType<Slider>(window.FindName("WorkspaceSlider")).IsEnabled);
                    string Text(string name) => Assert.IsType<TextBlock>(window.FindName(name)).Text;
                    Assert.Equal("2026-07-09", Text("ProjectDate"));
                    Assert.Contains("Road trip", Text("ProjectActivity"));
                    Assert.Contains("provisional", Text("ProjectThemeName"));
                    Assert.EndsWith("0", Text("ProjectRoute"));
                    Assert.Equal("Unsaved project", Text("SaveStatus"));
                    var duration = Assert.IsType<TextBox>(window.FindName("DurationInput"));
                    Assert.True(duration.IsEnabled);
                    Assert.Equal("15", duration.Text);
                    Assert.Contains("450 frames, indexed 0–449", Text("DurationSummary"));
                    duration.SetCurrentValue(TextBox.TextProperty, "10");
                    Assert.IsType<Button>(window.FindName("ApplyOutputButton"))
                        .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(10m, model.Project!.Intro.Seconds);
                    Assert.Contains("300 frames, indexed 0–299", Text("DurationSummary"));
                    var resolution = Assert.IsType<ComboBox>(window.FindName("IntroResolutionInput"));
                    var fps = Assert.IsType<ComboBox>(window.FindName("RateInput"));
                    var mode = Assert.IsType<ComboBox>(window.FindName("ModeInput"));
                    var bitrate = Assert.IsType<ComboBox>(window.FindName("BitrateInput"));
                    Assert.Equal(Core.IntroResolution.HD, resolution.SelectedValue);
                    Assert.Equal("30", fps.Text);
                    Assert.Equal(Core.RateMode.Quality, mode.SelectedItem);
                    resolution.SetCurrentValue(ComboBox.SelectedValueProperty, Core.IntroResolution.UHD);
                    fps.SetCurrentValue(ComboBox.TextProperty, "30000/1001");
                    mode.SetCurrentValue(ComboBox.SelectedItemProperty, Core.RateMode.Bitrate);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(System.Windows.Visibility.Visible, ((StackPanel)bitrate.Parent).Visibility);
                    bitrate.SetCurrentValue(ComboBox.TextProperty, "40");
                    Assert.IsType<TextBox>(window.FindName("MinimapHeightInput")).Text = "789";
                    Assert.IsType<Button>(window.FindName("ApplyOutputButton"))
                        .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Null(model.DurationError);
                    Assert.Contains("30000/1001 fps", Text("DurationSummary"));
                    Assert.Contains("3840×2160", Text("PresetSummary"));
                    Assert.Contains("40 Mb/s", Text("PresetSummary"));
                    Assert.Contains("960×789", Text("PresetSummary"));
                    Assert.True(Assert.IsType<Button>(window.FindName("CheckSizeButton")).IsEnabled);
                    var sizeCheck = model.CreateOutputCheck();
                    var checkWindow = new OutputCheckWindow(sizeCheck);
                    try
                    {
                        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        var preflightText = Assert.IsType<TextBlock>(checkWindow.FindName("SizeSummary"));
                        Assert.Contains("30000/1001 fps", preflightText.Text);
                        Assert.Contains("300 frames", preflightText.Text);
                        Assert.Contains("40 Mb/s", preflightText.Text);
                        var format = Assert.IsType<ComboBox>(checkWindow.FindName("FormatInput"));
                        format.SelectedValue = Export.OutputKind.PngSequence;
                        Assert.Contains("PNG sequence", preflightText.Text);
                        Assert.NotEmpty(Assert.IsType<TextBlock>(checkWindow.FindName("SizeNotice")).Text);
                        format.SelectedValue = Export.OutputKind.MinimapPng;
                        var width = Assert.IsType<TextBox>(checkWindow.FindName("WidthInput"));
                        var use = Assert.IsType<Button>(checkWindow.FindName("UseSizeButton"));
                        width.Text = "99999";
                        Assert.False(use.IsEnabled);
                        width.Text = "1052";
                        Assert.True(use.IsEnabled);
                        Assert.Contains("1052×789", preflightText.Text);
                        Assert.True(sizeCheck.UseSize());
                        Assert.Equal("1052", Assert.IsType<TextBox>(window.FindName("MinimapWidthInput")).Text);
                        Assert.Equal(960, model.Project.Output.Preset.MinimapWidth);
                    }
                    finally { checkWindow.Close(); }
                    var custom = Assert.IsType<CheckBox>(window.FindName("CustomPhaseToggle"));
                    Assert.False(custom.IsChecked);
                    var easing = Assert.IsType<ComboBox>(window.FindName("TravelEasingInput"));
                    Assert.Equal(4, easing.Items.Count);
                    Assert.Equal(Core.TravelEasing.Linear, easing.SelectedValue);
                    easing.SetCurrentValue(ComboBox.SelectedValueProperty, Core.TravelEasing.EaseInOut);
                    custom.IsChecked = true;
                    Assert.IsType<TextBox>(window.FindName("ApproachInput")).Text = "1";
                    Assert.IsType<TextBox>(window.FindName("TravelInput")).Text = "3";
                    Assert.IsType<TextBox>(window.FindName("HoldInput")).Text = "9";
                    Assert.IsType<Button>(window.FindName("ApplyOutputButton"))
                        .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(new Core.PhaseStarts(1, 3, 9), model.Project.Output.CustomPhases);
                    Assert.Equal(Core.TravelEasing.EaseInOut, model.Project.Output.Schedule!.Easing);
                    Assert.Contains("Ease in and out", Text("PhaseSummary"));
                    Assert.Contains("Custom", Text("PhaseSummary"));
                    Assert.IsType<Button>(window.FindName("ShortIntroButton"))
                        .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    Assert.False(custom.IsChecked);
                    Assert.NotNull(model.Project.Output.CustomPhases);
                    Assert.StartsWith("*", window.Title);
                    var open = Assert.IsType<MenuItem>(window.FindName("OpenMenu"));
                    Assert.Same(System.Windows.Input.ApplicationCommands.Open, open.Command);
                    var save = Assert.IsType<MenuItem>(window.FindName("SaveMenu"));
                    Assert.Same(System.Windows.Input.ApplicationCommands.Save, save.Command);
                    var import = Assert.IsType<MenuItem>(window.FindName("ImportMenu"));
                    Assert.Same(VanstersMapStudio.Views.MainWindow.ImportGpx, import.Command);
                    Assert.False(model.CanImport);
                    var replace = Assert.IsType<MenuItem>(window.FindName("ReplaceMenu"));
                    Assert.Same(VanstersMapStudio.Views.MainWindow.ReplaceGpx, replace.Command);
                    Assert.False(model.CanReplaceRecording);
                    var undo = Assert.IsType<MenuItem>(window.FindName("UndoMenu"));
                    var redo = Assert.IsType<MenuItem>(window.FindName("RedoMenu"));
                    Assert.Same(window, undo.CommandTarget);
                    Assert.Same(window, redo.CommandTarget);
                    Assert.Same(System.Windows.Input.ApplicationCommands.Undo, undo.Command);
                    Assert.Same(System.Windows.Input.ApplicationCommands.Redo, redo.Command);
                    var applied = model.Project.Output;
                    System.Windows.Input.ApplicationCommands.Undo.Execute(null, window);
                    Assert.NotSame(applied, model.Project.Output);
                    System.Windows.Input.ApplicationCommands.Redo.Execute(null, window);
                    Assert.Same(applied, model.Project.Output);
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

    [Fact]
    public void ExitMenuUsesCancelableWindowCloseFlowAndXAccessKey()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
                var window = new MainWindow(model);
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                System.ComponentModel.CancelEventHandler cancelClose = (_, e) => e.Cancel = true;
                window.Closing += cancelClose;
                try
                {
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var exit = Assert.IsType<MenuItem>(window.FindName("ExitMenu"));
                    Assert.Equal("E_xit", exit.Header?.ToString());

                    exit.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.False(closed);

                    window.Closing -= cancelClose;
                    exit.RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.True(closed);
                }
                finally
                {
                    window.Closing -= cancelClose;
                    if (!closed) window.Close();
                }
            }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Window initialization timed out.");
        Assert.Null(failure);
    }
}
