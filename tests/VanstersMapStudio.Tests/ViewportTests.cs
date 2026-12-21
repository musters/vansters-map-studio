using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class ViewportTests
{
    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "Ontario")
    {
        RouteSegments = [[new(-75.001, 46), new(-75, 46.001), new(-74.999, 46)]]
    };

    [Theory]
    [InlineData(960, 720, 1.25)]
    [InlineData(1441, 1081, 0.8)]
    [InlineData(3840, 2160, 64)]
    public void ZoomPreservesOffCenterGeographicAnchorAndPanFollowsPointer(int width, int height, double zoom)
    {
        var size = new FrameSize(width, height);
        var bounds = new RouteGeometry(Trip()).GetBounds()!;
        var before = new FrameTransform(bounds.Fit(size), size);
        var cursor = new PixelPoint(width * 0.17, height * 0.72);
        var anchor = before.ScreenToWorld(cursor);
        var moved = before.ZoomAt(cursor, bounds.Fit(size).MetresPerPixel / zoom);
        var after = new FrameTransform(moved, size);
        var projected = after.WorldToScreen(anchor);
        Assert.True(Accuracy.Within(cursor.X, projected.X, Accuracy.AlignmentPixels));
        Assert.True(Accuracy.Within(cursor.Y, projected.Y, Accuracy.AlignmentPixels));
        var utm = new Wgs84Utm(bounds.Projection.Grid.Zone, bounds.Projection.Grid.Hemisphere);
        var original = utm.Unproject(anchor);
        var current = utm.Unproject(after.ScreenToWorld(cursor));
        Assert.True(Accuracy.Within(original.Longitude, current.Longitude, Accuracy.InverseDegrees));
        Assert.True(Accuracy.Within(original.Latitude, current.Latitude, Accuracy.InverseDegrees));
        var drag = new FrameTransform(after.Pan(43.5, -17.25), size).WorldToScreen(anchor);
        Assert.True(Accuracy.Within(cursor.X + 43.5, drag.X, Accuracy.AlignmentPixels));
        Assert.True(Accuracy.Within(cursor.Y - 17.25, drag.Y, Accuracy.AlignmentPixels));
    }

    [Theory]
    [InlineData(801, 501, 1.25, 1001, 626)]
    [InlineData(960, 720, 1.5, 1440, 1080)]
    [InlineData(3840, 2160, 2, 4096, 2304)]
    public void CursorUsesRoundedAndCappedFrameDimensions(int width, int height, double dpi, int pixelsX, int pixelsY)
    {
        var surface = new ViewportSurface(new Size(width, height), new DpiScale(dpi, dpi));
        Assert.Equal(new FrameSize(pixelsX, pixelsY), surface.Frame);
        var pointer = surface.ToPixel(new Point(width * 0.25, height * 0.75));
        Assert.Equal(new PixelPoint(pixelsX * 0.25, pixelsY * 0.75), pointer);
        var fit = new RouteGeometry(Trip()).GetBounds()!.Fit(surface.Frame);
        var transform = new FrameTransform(fit, surface.Frame);
        var world = transform.ScreenToWorld(pointer);
        var zoom = transform.ZoomAt(pointer, fit.MetresPerPixel / 1.25);
        var after = new FrameTransform(zoom, surface.Frame).WorldToScreen(world);
        Assert.True(Accuracy.Within(pointer.X, after.X, Accuracy.AlignmentPixels));
        Assert.True(Accuracy.Within(pointer.Y, after.Y, Accuracy.AlignmentPixels));
    }

    private sealed class WaitingRenderer : IFrameRenderer
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            new Direct2DFrameRenderer().Measure(text, font, token);

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            SpinWait.SpinUntil(() => cancellationToken.IsCancellationRequested, TimeSpan.FromSeconds(5));
            cancellationToken.ThrowIfCancellationRequested();
            return new([]);
        }
    }

    [Fact]
    public async Task ClosingCancelsRenderingAndDoesNotPublishAnotherBitmap()
    {
        var renderer = new WaitingRenderer();
        var trip = Trip();
        using var model = new MapViewportViewModel(trip, renderer);
        await model.ResizeAsync(new(320, 240));
        var load = model.LoadAsync();
        await renderer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        model.Dispose();
        await load.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(model.Image);
    }

    [Fact]
    public void RejectsInvalidCoordinatesAndScale()
    {
        var transform = new FrameTransform(new FrameCamera(new MapPoint(0, 0), 1), new FrameSize(100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => transform.ZoomAt(default, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => transform.ZoomAt(new(double.NaN, 0), 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => transform.ScreenToWorld(new(0, double.PositiveInfinity)));
    }

    [Fact]
    public async Task UnsupportedGridProducesGuidanceWithoutAFrame()
    {
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "Ontario")
        {
            RouteSegments = [[new(-75, 46), new(-81, 46)]]
        };
        using var viewport = new MapViewportViewModel(project, new Direct2DFrameRenderer());
        await viewport.ResizeAsync(new(320, 240));
        await viewport.LoadAsync();
        Assert.Contains("zones", viewport.Status);
        Assert.Null(viewport.Image);
    }

    [Fact]
    public async Task ReadOnlySeekUsesFractionalRatesAndRejectsInvalidInputWithoutMoving()
    {
        var trip = Trip();
        trip.SetOutput(15, new ExportPreset(IntroResolution.HD, 30000, 1001, 960, 720, ExportPreset.Default.Control));
        var output = trip.Output;
        using var model = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        await model.ResizeAsync(new(320, 240));
        model.ShowIntroCamera = true;
        await model.LoadAsync();
        model.SeekText = " 300 ";
        await model.SeekAsync();
        Assert.Equal(300, model.IntroFrame);
        Assert.Equal($"{10.010m:F3} s", model.FrameTime);
        var frame = model.Image;
        Assert.NotNull(frame);
        foreach (string invalid in new[] { "", "-1", "3.5", "450", "2147483648" })
        {
            model.SeekText = invalid;
            await model.SeekAsync();
            Assert.Contains("0 to 449", model.SeekError);
            Assert.Equal(300, model.IntroFrame);
            Assert.Same(frame, model.Image);
        }
        model.SeekText = "0300";
        await model.SeekAsync();
        Assert.Null(model.SeekError);
        Assert.Equal("300", model.SeekText);
        Assert.Same(output, trip.Output);
    }

    [Fact]
    public void CompiledWindowRendersNavigatesResizesAndFits()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var trip = Trip();
                    var clock = new PlaybackTests.PreviewClock();
                    using var model = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), clock: clock);
                    var window = new MapViewportWindow(model);
                    try
                    {
                        await model.ResizeAsync(new(320, 240));
                        await model.LoadAsync();
                        Assert.NotNull(model.Image);
                        Assert.True(model.Image.IsFrozen);
                        Assert.Equal(320, model.Image.PixelWidth);
                        Assert.Contains("32618", model.Status);
                        var fit = model.Camera;
                        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                        var cameraToggle = Assert.IsType<CheckBox>(window.FindName("CameraToggle"));
                        var cameraSlider = Assert.IsType<Slider>(window.FindName("CameraSlider"));
                        var panel = Assert.IsType<DockPanel>(window.Content);
                        var surface = Assert.IsType<RouteSurface>(window.FindName("Surface"));
                        System.Windows.Size Layout()
                        {
                            var available = new System.Windows.Size(940, 638);
                            panel.Measure(available);
                            panel.Arrange(new System.Windows.Rect(available));
                            panel.UpdateLayout();
                            return surface.RenderSize;
                        }
                        var initialSize = Layout();
                        Assert.True(initialSize.Height > 0);
                        Assert.Same(System.Windows.Input.NavigationCommands.BrowseBack,
                            Assert.IsType<Button>(window.FindName("PreviousView")).Command);
                        Assert.Same(System.Windows.Input.NavigationCommands.BrowseForward,
                            Assert.IsType<Button>(window.FindName("NextView")).Command);
                        Assert.False(cameraSlider.IsEnabled);
                        Assert.Equal(449, cameraSlider.Maximum);
                        var manualProgress = Assert.IsType<Slider>(window.FindName("ProgressSlider"));
                        var input = Assert.IsType<TextBox>(window.FindName("FrameInput"));
                        var time = Assert.IsType<TextBlock>(window.FindName("FrameTime"));
                        Assert.False(input.IsEnabled);
                        cameraToggle.IsChecked = true;
                        Assert.True(input.IsEnabled);
                        Assert.False(manualProgress.IsEnabled);
                        Assert.True(cameraSlider.IsEnabled);
                        Assert.Equal(initialSize, Layout());
                        Assert.Equal(fit.MetresPerPixel * 2, model.Camera.MetresPerPixel);
                        cameraSlider.Value = 90;
                        Assert.Equal(fit.MetresPerPixel * 1.5, model.Camera.MetresPerPixel);
                        Assert.Equal(0, manualProgress.Value);
                        cameraSlider.Value = 255;
                        Assert.Equal(50, manualProgress.Value);
                        cameraSlider.Value = 390;
                        Assert.Equal(100, manualProgress.Value);
                        Assert.Equal(fit, model.Camera);
                        Assert.Contains("Final hold", model.CameraPhase);
                        var renderer = new Direct2DFrameRenderer();
                        var route = new RouteGeometry(trip);
                        var bounds = route.GetBounds()!;
                        var theme = trip.Theme.Current;
                        var snapshot = new IntroSnapshot(trip.Output,
                            RouteOnlyMap.Prepare(route, bounds.Projection, theme, trip.Layers), bounds,
                            MapLabelLayout.Prepare(trip.Labels, theme, bounds.Projection, renderer), trip.Margins);
                        void Click(string name) => Assert.IsType<Button>(window.FindName(name))
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        foreach (int index in new[] { 449, 0, 228 })
                        {
                            if (index == 228) input.Text = "228";
                            Click(index switch { 0 => "FirstFrameButton", 449 => "LastFrameButton", _ => "SeekButton" });
                            Assert.Equal(index, model.IntroFrame);
                            Assert.Equal(index, cameraSlider.Value);
                            Assert.Equal($"{index}", input.Text);
                            Assert.Equal($"{index / 30m:F3} s", time.Text);
                            await model.SeekAsync();
                            var expected = snapshot.EvaluatePreview(index, model.Size);
                            var pixels = new byte[model.Size.ByteCount];
                            renderer.Render(expected.Scene, expected.Camera, expected.Size, expected.State, pixels);
                            var actual = new byte[pixels.Length];
                            model.Image!.CopyPixels(actual, model.Size.Stride, 0);
                            Assert.True(Accuracy.ChannelsMatch(pixels, actual, Accuracy.RenderChannel));
                        }
                        var play = Assert.IsType<Button>(window.FindName("PlayPauseButton"));
                        Click("PlayPauseButton");
                        Assert.Equal("Pause", play.Content);
                        clock.Advance(TimeSpan.FromMilliseconds(100));
                        await model.AdvancePlaybackAsync();
                        Assert.Equal(231, cameraSlider.Value);
                        Assert.Equal("231", input.Text);
                        Assert.True(model.IsPlaying);
                        Click("PlayPauseButton");
                        Assert.Equal("Play", play.Content);
                        Click("StepBackButton");
                        Assert.Equal(230, model.IntroFrame);
                        Click("StepForwardButton");
                        Assert.Equal(231, model.IntroFrame);
                        Click("StopButton");
                        Assert.Equal(0, model.IntroFrame);
                        Click("PlayPauseButton");
                        await model.PanAsync(5, 0);
                        Assert.False(model.IsPlaying);
                        Assert.False(input.IsEnabled);
                        Assert.True(manualProgress.IsEnabled);
                        Assert.Equal(0, manualProgress.Value);
                        Assert.False(cameraToggle.IsChecked);
                        Assert.Equal(initialSize, Layout());
                        await model.FitAsync();
                        Assert.False(cameraToggle.IsChecked);
                        Assert.False(Assert.IsType<Button>(window.FindName("ImportIconButton")).IsEnabled);
                        Assert.True(Assert.IsType<Button>(window.FindName("LabelsButton")).IsEnabled);
                        await LayerControlTests.CheckPanelAsync(window, model, trip);
                        var labels = new MapLabelsWindow(model);
                        try
                        {
                            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                            var editor = Assert.IsType<MapLabelsViewModel>(labels.DataContext);
                            var title = Assert.IsType<TextBox>(labels.FindName("TitleInput"));
                            Assert.Equal("Lake", title.Text);
                            title.Text = new string('W', 40);
                            Assert.IsType<TextBox>(labels.FindName("TitleFamilyInput")).Text = "Missing VMS 89814";
                            Assert.IsType<TextBox>(labels.FindName("HaloInput")).Text = "3";
                            var grid = Assert.IsType<DataGrid>(labels.FindName("PlaceGrid"));
                            Assert.Same(editor.Places, grid.ItemsSource);
                            Assert.IsType<Button>(labels.FindName("AddPlaceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Assert.Single(editor.Places);
                            Assert.IsType<Button>(labels.FindName("RemovePlaceButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Assert.Empty(editor.Places);
                            editor.Places.Add(new() { Text = "Island\U0010FFFF", Longitude = "-75", Latitude = "46" });
                            Assert.True(await model.ApplyLabelsAsync(editor), editor.Error);
                            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                            var warning = Assert.IsType<TextBlock>(window.FindName("LabelWarning"));
                            Assert.Contains("Title may extend outside", warning.Text);
                            Assert.Contains("Segoe UI", warning.Text);
                            Assert.Contains("U+10FFFF", warning.Text);
                            Assert.Equal(3, trip.Labels.HaloPixels);
                            Assert.Equal(fit, model.Camera);
                            var restore = model.CreateLabelEditor();
                            restore.Title = "Lake";
                            restore.TitleFamily = "Segoe UI";
                            restore.Places.Clear();
                            Assert.True(await model.ApplyLabelsAsync(restore));
                            Assert.Null(model.LabelWarning);
                        }
                        finally { labels.Close(); }
                        var rights = new IconRightsWindow();
                        try
                        {
                            Assert.False(rights.Rights.Original);
                            Assert.IsType<TextBox>(rights.FindName("Creator")).Text = "Artist";
                            Assert.Equal("Artist", rights.Rights.Creator);
                        }
                        finally { rights.Close(); }
                        var slider = Assert.IsType<Slider>(window.FindName("ProgressSlider"));
                        Assert.Equal(0, slider.Value);
                        var initial = model.Image;
                        slider.Value = 50;
                        await model.FitAsync();
                        Assert.Equal(50, model.ProgressPercent);
                        Assert.NotSame(initial, model.Image);
                        Assert.Equal(fit, model.Camera);
                        var icon = Assert.IsType<ComboBox>(window.FindName("IconInput"));
                        var markerSize = Assert.IsType<TextBox>(window.FindName("MarkerSizeInput"));
                        var applyMarker = Assert.IsType<Button>(window.FindName("ApplyMarkerButton"));
                        var orient = Assert.IsType<CheckBox>(window.FindName("OrientMarkerInput"));
                        Assert.False(orient.IsChecked);
                        orient.IsChecked = true;
                        icon.SelectedItem = ActivityIcon.Vehicle;
                        markerSize.Text = "40";
                        applyMarker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await model.FitAsync();
                        Assert.Equal(ActivityIcon.Vehicle, trip.Theme.Current.Icon);
                        Assert.Equal(40, trip.Theme.Current.ActivitySizePixels);
                        Assert.True(trip.Theme.Current.OrientMarker);
                        Assert.Equal(50, model.ProgressPercent);
                        var width = Assert.IsType<TextBox>(window.FindName("WidthInput"));
                        var cap = Assert.IsType<ComboBox>(window.FindName("CapInput"));
                        var join = Assert.IsType<ComboBox>(window.FindName("JoinInput"));
                        var apply = Assert.IsType<Button>(window.FindName("ApplyStrokeButton"));
                        Assert.True(apply.IsEnabled);
                        Assert.Equal("8", width.Text);
                        width.Text = "10";
                        Assert.IsType<TextBox>(window.FindName("ProgressWidthInput")).Text = "6";
                        cap.SelectedItem = StrokeCap.Square;
                        join.SelectedItem = StrokeJoin.Round;
                        var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        model.PropertyChanged += (_, change) =>
                        {
                            if (change.PropertyName == nameof(model.CanEditStroke) && model.CanEditStroke)
                                rendered.TrySetResult();
                        };
                        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        await rendered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        Assert.Equal(10, trip.Theme.Current.RouteWidthPixels);
                        Assert.Equal(6, trip.Theme.Current.ProgressWidthPixels);
                        Assert.Equal(StrokeCap.Square, trip.Theme.Current.RouteCap);
                        Assert.Equal(StrokeJoin.Round, trip.Theme.Current.RouteJoin);
                        Assert.Equal(fit, model.Camera);
                        var zoom = Assert.IsType<Button>(window.FindName("ZoomInButton"));
                        zoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.True(model.Camera.MetresPerPixel < fit.MetresPerPixel);
                        var pan = model.PanAsync(8, 12);
                        var changed = model.Camera;
                        Assert.NotEqual(fit.Center, changed.Center);
                        await model.ResizeAsync(new(480, 270));
                        await pan;
                        Assert.Equal(changed, model.Camera);
                        Assert.Equal(480, model.Image.PixelWidth);
                        await model.FitAsync();
                        Assert.Equal(new RouteGeometry(trip).GetBounds()!.Fit(model.Size), model.Camera);
                        await model.ResizeAsync(new(320, 240));
                        Assert.Equal(fit, model.Camera);
                        var travel = Assert.IsType<TextBox>(window.FindName("TravelSecondsInput"));
                        Assert.Equal("9", travel.Text);
                        travel.Text = "18";
                        Click("ApplySpeedButton");
                        await model.SeekAsync();
                        Assert.True(cameraToggle.IsChecked);
                        Assert.Equal(719, cameraSlider.Maximum);
                        Assert.Equal(120, cameraSlider.Value);
                        Assert.Equal(24m, trip.Intro.Seconds);
                        travel.Text = "4";
                        Click("ApplySpeedButton");
                        await model.SeekAsync();
                        Assert.Equal(299, cameraSlider.Maximum);
                        Assert.Equal(10m, trip.Intro.Seconds);
                    }
                    finally { window.Close(); }
                }
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }
}
