using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio.Views;

public partial class MapViewportWindow : Window
{
    private ViewportSurface? _surface;
    private const double ZoomStep = 1.25;
    private const double WheelDetent = 120;
    private const double KeyboardPanFraction = 0.1;
    private readonly MapViewportViewModel _model;
    private PixelPoint? _drag;

    public MapViewportWindow(MapViewportViewModel model)
    {
        _model = model;
        InitializeComponent();
        LayerToggle.Checked += (_, _) => LandmarkToggle.IsChecked = false;
        DataContext = model;
        model.PropertyChanged += PlaybackChanged;
    }

    private void PlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(_model.IsPlaying)) return;
        if (_model.IsPlaying) CompositionTarget.Rendering += DisplayFrame;
        else CompositionTarget.Rendering -= DisplayFrame;
    }

    private void DisplayFrame(object? sender, EventArgs e) => _ = _model.AdvancePlaybackAsync();

    protected override void OnClosed(EventArgs e)
    {
        _model.Pause();
        _model.PropertyChanged -= PlaybackChanged;
        base.OnClosed(e);
    }

    private async void LoadMap(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadMap;
        Surface.Focus();
        ResizeSurface();
        await _model.LoadAsync();
    }

    private void SurfaceChanged(object sender, SizeChangedEventArgs e) => ResizeSurface();
    private void DisplayChanged(object sender, DpiChangedEventArgs e) => ResizeSurface();

    private void ResizeSurface()
    {
        if (!IsLoaded || Surface.ActualWidth <= 0 || Surface.ActualHeight <= 0) return;
        _surface = new ViewportSurface(Surface.RenderSize, VisualTreeHelper.GetDpi(Surface));
        if (Surface.IsMouseCaptured) Surface.ReleaseMouseCapture();
        _ = _model.ResizeAsync(_surface.Frame);
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        Surface.Focus();
        if (_surface != null && Surface.CaptureMouse()) _drag = _surface.ToPixel(e.GetPosition(Surface));
    }

    private void OpenLandmarks(object sender, RoutedEventArgs e)
    {
        LayerToggle.IsChecked = false;
        _model.Pause();
        // Let the toggle's visibility binding run before moving into the panel.
        Dispatcher.InvokeAsync(() =>
        {
            if (LandmarkToggle.IsChecked != true || !IsActive) return;
            if (SavedList.HasItems) SavedList.Focus();
            else Longitude.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async void FindCoordinates(object sender, RoutedEventArgs e) => await _model.FindCoordinatesAsync();
    private async void FindDistance(object sender, RoutedEventArgs e) => await _model.FindDistanceAsync();
    private void AddLandmark(object sender, RoutedEventArgs e) => _model.CreateLandmark();

    private void NewMinimap(object sender, RoutedEventArgs e) => ShowMinimap(true);
    private void OpenMinimap(object sender, RoutedEventArgs e) => ShowMinimap(false);

    private void ShowMinimap(bool create)
    {
        using var editor = _model.OpenMinimap(create);
        if (editor != null) new MinimapEditorWindow(editor) { Owner = this }.ShowDialog();
    }

    private void DeleteLandmark(object sender, RoutedEventArgs e)
    {
        if (_model.DeleteLandmark(review => new DeleteLandmarkWindow(review) { Owner = this }.ShowDialog() == true))
            SavedList.Focus();
    }

    private void EditLandmark(object sender, RoutedEventArgs e)
    {
        _model.Pause();
        if (_model.CreateLandmarkEditor() is { } draft)
            new LandmarkEditorWindow(_model, draft) { Owner = this }.ShowDialog();
    }

    private bool _panned;

    private void Drag(object sender, MouseEventArgs e)
    {
        if (_surface == null || _drag is not { } previous || e.LeftButton != MouseButtonState.Pressed) return;
        var current = _surface.ToPixel(e.GetPosition(Surface));
        if (!_panned && LandmarkToggle.IsChecked == true &&
            Math.Abs(current.X - previous.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - previous.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (current == previous) return;
        _ = _model.PanAsync(current.X - previous.X, current.Y - previous.Y, _panned);
        _panned = true;
        _drag = current;
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        var click = _panned ? null : _drag;
        Surface.ReleaseMouseCapture();
        if (LandmarkToggle.IsChecked == true && click is { } pixel) _ = _model.FindAtPixelAsync(pixel);
    }

    private void StopDrag(object sender, MouseEventArgs e)
    {
        _drag = null;
        _panned = false;
    }

    private void BeginOpacity(object sender, MouseButtonEventArgs e) => _model.SetLayerDrag(true);
    private void EndOpacity(object sender, MouseEventArgs e) => _model.SetLayerDrag(false);

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (_surface == null) return;
        _ = _model.ZoomAsync(_surface.ToPixel(e.GetPosition(Surface)), Math.Pow(ZoomStep, e.Delta / WheelDetent));
        e.Handled = true;
    }

    private Task ZoomCenter(double factor) =>
        _model.ZoomAsync(new PixelPoint(_model.Size.Width / 2d, _model.Size.Height / 2d), factor);

    private void ZoomIn(object sender, RoutedEventArgs e) => _ = ZoomCenter(ZoomStep);
    private void ZoomOut(object sender, RoutedEventArgs e) => _ = ZoomCenter(1 / ZoomStep);
    private void Fit(object sender, RoutedEventArgs e) => _ = _model.FitAsync();
    private void CanGoBack(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanGoBack;
    private void CanGoForward(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _model.CanGoForward;
    private void GoBack(object sender, ExecutedRoutedEventArgs e) => _ = _model.NavigateViewAsync(false);
    private void GoForward(object sender, ExecutedRoutedEventArgs e) => _ = _model.NavigateViewAsync(true);

    private void EditLabels(object sender, RoutedEventArgs e)
    {
        _model.Pause();
        new MapLabelsWindow(_model) { Owner = this }.ShowDialog();
        Surface.Focus();
    }

    private async void ApplyStroke(object sender, RoutedEventArgs e)
    {
        await _model.ApplyStrokeAsync();
        if (IsLoaded && _model.StrokeError == null) Surface.Focus();
    }

    private async void ImportIcon(object sender, RoutedEventArgs e)
    {
        _model.Pause();
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import activity icon", Filter = "PNG or simple SVG|*.png;*.svg", CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var rights = new IconRightsWindow { Owner = this };
        if (rights.ShowDialog() == true)
            await _model.ImportIconAsync(dialog.FileName, rights.Rights);
    }

    private async void UseBuiltIn(object sender, RoutedEventArgs e) => await _model.UseBuiltInAsync();

    private async void ApplyMarker(object sender, RoutedEventArgs e) => await _model.ApplyMarkerAsync();

    private async void ApplySpeed(object sender, RoutedEventArgs e) => await _model.ApplySpeedAsync();

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (_model.IsPlaying) _model.Pause();
        else _model.Play();
    }

    private void StopPlayback(object sender, RoutedEventArgs e) => _model.Stop();
    private void StepBack(object sender, RoutedEventArgs e) => _model.StepBack();
    private void StepForward(object sender, RoutedEventArgs e) => _model.StepForward();

    private void SeekFirst(object sender, RoutedEventArgs e) => _model.IntroFrame = 0;
    private void SeekLast(object sender, RoutedEventArgs e) => _model.IntroFrame = _model.LastIntroFrame;
    private void SeekFrame(object sender, RoutedEventArgs e) => _ = _model.SeekAsync();

    private void Navigate(object sender, KeyEventArgs e)
    {
        // Leave selection, caret movement and Escape to an open drop-down.
        if (SavedList.IsDropDownOpen || MinimapList.IsDropDownOpen || IconInput.IsDropDownOpen ||
            CapInput.IsDropDownOpen || JoinInput.IsDropDownOpen) return;
        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
                return;
            }
            if (e.Key == Key.F6)
            {
                e.Handled = Surface.Focus();
                return;
            }
            if (e.Key == Key.Enter)
            {
                if (e.OriginalSource == FrameInput) _ = _model.SeekAsync();
                else if (e.OriginalSource == TravelSecondsInput) _ = _model.ApplySpeedAsync();
                else if (e.OriginalSource == Longitude || e.OriginalSource == Latitude) _ = _model.FindCoordinatesAsync();
                else if (e.OriginalSource == Metres) _ = _model.FindDistanceAsync();
                else return;
                e.Handled = true;
                return;
            }
        }
        if (e.OriginalSource != Surface || (Keyboard.Modifiers != ModifierKeys.None &&
            !(Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.OemPlus))) return;
        double dx = _model.Size.Width * KeyboardPanFraction;
        double dy = _model.Size.Height * KeyboardPanFraction;
        switch (e.Key)
        {
            case Key.Left: _ = _model.PanAsync(dx, 0); break;
            case Key.Right: _ = _model.PanAsync(-dx, 0); break;
            case Key.Up: _ = _model.PanAsync(0, dy); break;
            case Key.Down: _ = _model.PanAsync(0, -dy); break;
            case Key.Add or Key.OemPlus: _ = ZoomCenter(ZoomStep); break;
            case Key.Subtract or Key.OemMinus: _ = ZoomCenter(1 / ZoomStep); break;
            case Key.Home: _ = _model.FitAsync(); break;
            default: return;
        }
        e.Handled = true;
    }
}
