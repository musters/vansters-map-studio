using System;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed partial class MapViewportViewModel(AdventureProject project,
    IFrameRenderer renderer, bool readOnly = false, IconStore? icons = null, TimeProvider? clock = null,
    OfflineMapStore? maps = null, ReferenceRouteStore? references = null, IDiagnosticLog? diagnostics = null)
    : ObservableObject, IDisposable
{
    private readonly RouteGeometry _route = new(project);
    private ProjectTheme ProjectTheme => project.Theme;
    private const double MaximumZoom = 4096;
    private const double MinimumZoom = 1d / 16;
    private double _manualPercent;
    private double _progressPercent;
    public string ProgressLabel { get; private set => SetProperty(ref field, value); } = "0%";
    public double ProgressPercent
    {
        get => _progressPercent;
        set
        {
            if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (ShowIntroCamera) return;
            if (_highlight != null && value != _manualPercent) ClearHighlight();
            _manualPercent = Math.Clamp(value, 0, 100);
            if (DisplayProgress(_manualPercent) && _scene != null && Size != default)
                _ = RefreshAsync();
        }
    }

    private bool DisplayProgress(double percent)
    {
        if (!SetProperty(ref _progressPercent, percent, nameof(ProgressPercent))) return false;
        ProgressLabel = percent switch
        {
            > 0 and < 0.1 => $"<{0.1:0.0}%",
            > 99.9 and < 100 => $">{99.9:0.0}%",
            _ => $"{percent:0.#}%"
        };
        return true;
    }
    private readonly CancellationTokenSource _lifetime = new();
    private RouteBounds? _bounds;
    private RouteOnlyMap? _scene;
    private const string LabelsUnavailable = "Map labels unavailable. Check the text and installed fonts in Labels and margins.";
    private bool _fitted = true;
    private readonly record struct ViewPosition(FrameCamera Camera, bool Fitted);
    private readonly EditHistory<ViewPosition> _views = new(new(default, true));
    public bool CanGoBack => _views.CanUndo && !_lifetime.IsCancellationRequested;
    public bool CanGoForward => _views.CanRedo && !_lifetime.IsCancellationRequested;

    public Task NavigateViewAsync(bool forward)
    {
        if (!(forward ? CanGoForward : CanGoBack) || _bounds == null || Size == default) return Task.CompletedTask;
        var view = forward ? _views.Redo() : _views.Undo();
        LeaveCameraPreview();
        _fitted = view.Fitted;
        Camera = _fitted ? _bounds.Fit(Size) : view.Camera;
        return RefreshAsync();
    }
    private bool _pending;
    private Task _rendering = Task.CompletedTask;
    private BitmapSource? _image;
    private string _status = "Preparing route…";
    public BitmapSource? Image { get => _image; private set => SetProperty(ref _image, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public FrameCamera Camera { get; private set; }
    public FrameSize Size { get; private set; }
    public int? MapEpsg => _bounds?.Projection.TargetEpsg;

    private readonly ProjectOutput _output = project.Output;
    public int LastIntroFrame { get; } = project.Intro.LastFrameIndex;
    public bool HasIntroCamera => _output.Schedule != null;
    public string CameraPhase { get; private set => SetProperty(ref field, value); } =
        project.Output.Schedule == null ? "Needs four frames" : "Intro preview off";
    private int? PreviewFrame => ShowIntroCamera ? IntroFrame : null;
    private bool _showIntroCamera;
    public bool ShowIntroCamera
    {
        get => _showIntroCamera;
        set
        {
            if (!HasIntroCamera || !SetProperty(ref _showIntroCamera, value)) return;
            if (value) _ = PreviewCameraAsync();
            else _ = FitAsync();
        }
    }

    private void LeaveCameraPreview()
    {
        Pause();
        SetProperty(ref _showIntroCamera, false, nameof(ShowIntroCamera));
        ResetSeekInput();
        DisplayProgress(_manualPercent);
        if (HasIntroCamera) CameraPhase = "Intro preview off";
    }

    private int _introFrame;
    public int IntroFrame
    {
        get => _introFrame;
        set
        {
            Pause();
            MovePlayhead(Math.Clamp(value, 0, LastIntroFrame));
        }
    }

    private void MovePlayhead(int index)
    {
        bool changed = SetProperty(ref _introFrame, index, nameof(IntroFrame));
        ResetSeekInput();
        if (!changed) return;
        FrameTime = $"{_output.Timing.FrameStartSeconds(index):F3} s";
        if (ShowIntroCamera) _ = PreviewCameraAsync();
    }

    public string FrameTime { get; private set => SetProperty(ref field, value); } = $"{0:F3} s";
    private string _seekText = "0";
    public string SeekText
    {
        get => _seekText;
        set
        {
            if (!SetProperty(ref _seekText, value)) return;
            Pause();
            SeekError = null;
        }
    }
    public string? SeekError { get; private set => SetProperty(ref field, value); }

    private void ResetSeekInput()
    {
        SetProperty(ref _seekText, IntroFrame.ToString(CultureInfo.CurrentCulture), nameof(SeekText));
        SeekError = null;
    }

    public Task SeekAsync()
    {
        if (!ShowIntroCamera) return Task.CompletedTask;
        if (!int.TryParse(SeekText.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int index) ||
            index > LastIntroFrame)
        {
            SeekError = $"Enter a frame from 0 to {LastIntroFrame}";
            return Task.CompletedTask;
        }
        IntroFrame = index;
        return _rendering;
    }

    private Task PreviewCameraAsync()
    {
        if (_bounds == null || Size == default || _output.Schedule is not { } schedule) return Task.CompletedTask;
        var phase = schedule.AtFrame(IntroFrame).Phase;
        string name = phase == IntroPhase.FinalHold ? "Final hold" : phase.ToString();
        CameraPhase = $"{name} · {IntroFrame} / {LastIntroFrame}";
        Camera = schedule.CameraAt(IntroFrame, _bounds, Size);
        DisplayProgress(schedule.ProgressAt(IntroFrame) * 100);
        return RefreshAsync();
    }

    public StrokeCap[] Caps { get; } = Enum.GetValues<StrokeCap>();
    public StrokeJoin[] Joins { get; } = Enum.GetValues<StrokeJoin>();
    public string WidthText { get; set; } = project.Theme.Current.RouteWidthPixels.ToString(CultureInfo.CurrentCulture);
    public string ProgressWidthText { get; set; } = project.Theme.Current.ProgressWidthPixels.ToString(CultureInfo.CurrentCulture);
    public StrokeCap Cap { get; set; } = project.Theme.Current.RouteCap;
    public StrokeJoin Join { get; set; } = project.Theme.Current.RouteJoin;
    private bool _canEditStroke;
    public bool CanEditStroke { get => _canEditStroke; private set => SetProperty(ref _canEditStroke, value); }
    private string? _strokeError;
    public string? StrokeError { get => _strokeError; private set => SetProperty(ref _strokeError, value); }

    private IconImage? _customImage;
    private string _iconStatus = icons == null ? "Save the project to import an icon." : "Built-in icon";
    public string IconStatus { get => _iconStatus; private set => SetProperty(ref _iconStatus, value); }
    public bool HasIconStore => icons != null;
    private bool _hasCustomIcon = icons?.Selected != null;
    public bool HasCustomIcon { get => _hasCustomIcon; private set => SetProperty(ref _hasCustomIcon, value); }

    public async Task ImportIconAsync(string path, IconRights rights)
    {
        if (!CanEditStroke || icons == null || _lifetime.IsCancellationRequested) return;
        var token = _lifetime.Token;
        CanEditStroke = false;
        MarkerError = null;
        try
        {
            var image = await icons.ImportAsync(path, rights, token);
            if (token.IsCancellationRequested) return;
            _customImage = image;
            IconStatus = $"Custom icon · {icons.Creator}";
            HasCustomIcon = true;
            await RefreshAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (IsImageFailure(error))
        {
            string detail = error is InvalidDataException or ResourceCapacityException ? error.Message :
                "Check the PNG or SVG format, permissions and project folder.";
            MarkerError = await FailureNotice.WithIdAsync(diagnostics, DiagnosticEvent.ImportFailed,
                $"Icon import failed. {detail}");
        }
        finally { CanEditStroke = !token.IsCancellationRequested; }
    }

    public Task UseBuiltInAsync()
    {
        if (!CanEditStroke || icons == null || _lifetime.IsCancellationRequested) return Task.CompletedTask;
        icons.UseBuiltIn();
        _customImage = null;
        IconStatus = "Built-in icon";
        MarkerError = null;
        HasCustomIcon = false;
        return RefreshAsync();
    }

    private static bool IsImageFailure(Exception error) => error is IOException or InvalidDataException or
        UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException or
        InvalidOperationException or COMException or OverflowException or XmlException or OutOfMemoryException;

    public ActivityIcon[] Icons { get; } = Enum.GetValues<ActivityIcon>();
    public ActivityIcon Icon { get; set; } = project.Theme.Current.Icon;
    public bool OrientMarker { get; set; } = project.Theme.Current.OrientMarker;
    public string MarkerSizeText { get; set; } = project.Theme.Current.ActivitySizePixels.ToString(CultureInfo.CurrentCulture);
    private string? _markerError;
    public string? MarkerError { get => _markerError; private set => SetProperty(ref _markerError, value); }

    public Task ApplyMarkerAsync()
    {
        if (!CanEditStroke || _scene == null || _lifetime.IsCancellationRequested) return Task.CompletedTask;
        if (!Enum.IsDefined(Icon) ||
            !float.TryParse(MarkerSizeText, NumberStyles.Float, CultureInfo.CurrentCulture, out float size) ||
            !float.IsFinite(size) || size <= 0)
        {
            MarkerError = "Select an icon and enter a positive marker size in pixels.";
            return Task.CompletedTask;
        }
        MarkerError = null;
        var projectTheme = ProjectTheme;
        var current = projectTheme.Current;
        if (Icon == current.Icon && size == current.ActivitySizePixels && OrientMarker == current.OrientMarker) return Task.CompletedTask;
        projectTheme.SetOverrides(projectTheme.Overrides with
        {
            OrientMarker = OrientMarker == projectTheme.Defaults.OrientMarker ? null : OrientMarker,
            Icon = Icon == projectTheme.Defaults.Icon ? null : Icon,
            ActivitySizePixels = size == projectTheme.Defaults.ActivitySizePixels ? null : size
        });
        return RefreshAsync();
    }

    public async Task ApplyStrokeAsync()
    {
        if (!CanEditStroke || _scene == null || _lifetime.IsCancellationRequested) return;
        if (!float.TryParse(WidthText, NumberStyles.Float, CultureInfo.CurrentCulture, out float width) ||
            !float.TryParse(ProgressWidthText, NumberStyles.Float, CultureInfo.CurrentCulture, out float progressWidth) ||
            !float.IsFinite(width) || width <= 0 || !float.IsFinite(progressWidth) || progressWidth <= 0 ||
            !Enum.IsDefined(Cap) || !Enum.IsDefined(Join))
        {
            StrokeError = "Enter positive widths in pixels and select a cap and join.";
            return;
        }
        StrokeError = null;
        var projectTheme = ProjectTheme;
        var current = projectTheme.Current;
        if (width == current.RouteWidthPixels && progressWidth == current.ProgressWidthPixels &&
            Cap == current.RouteCap && Join == current.RouteJoin) return;

        var defaults = projectTheme.Defaults;
        var edits = projectTheme.Overrides with
        {
            RouteWidthPixels = width == defaults.RouteWidthPixels ? null : width,
            ProgressWidthPixels = progressWidth == defaults.ProgressWidthPixels ? null : progressWidth,
            RouteCap = Cap == defaults.RouteCap ? null : Cap,
            RouteJoin = Join == defaults.RouteJoin ? null : Join
        };
        projectTheme.SetOverrides(edits);
        CanEditStroke = false;
        try { await RefreshAsync(); }
        finally { CanEditStroke = !_lifetime.IsCancellationRequested; }
    }

    public async Task LoadAsync()
    {
        var token = _lifetime.Token;
        try
        {
            var theme = ProjectTheme.Current;
            var display = project.Layers;
            var (bounds, map) = await Task.Run(() =>
            {
                var extent = _route.GetBounds(token: token)
                    ?? throw new ArgumentException("No route locations are available.");
                return (extent, RouteOnlyMap.Prepare(_route, extent.Projection, theme, display, token));
            }, token);
            if (token.IsCancellationRequested) return;
            if (project.BaseMap is { } selected && display.Terrain.Visible)
            {
                try
                {
                    if (maps == null) throw new InvalidDataException("Open the saved project to verify its map.");
                    var raster = await maps.LoadAsync(selected, token);
                    if (token.IsCancellationRequested) return;
                    map = map.WithBaseMap(raster);
                }
                catch (Exception error) when (IsImageFailure(error))
                {
                    string detail = error is InvalidDataException ? error.Message : "Check the managed PNG and Settings.";
                    Status = $"Offline map unavailable. {detail} Restore it or hide the map in Project explorer.";
                    return;
                }
            }
            if (project.ReferenceAssetId is Guid referenceId && display.ReferenceRoute.Visible)
            {
                try
                {
                    if (references == null) throw new InvalidDataException("Open the saved project to verify the reference.");
                    var parts = await references.LoadAsync(referenceId, bounds.Projection, token);
                    map = await Task.Run(() => map.WithReference(parts, token), token);
                    if (token.IsCancellationRequested) return;
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    Status = "Reference GPX unavailable. Restore the managed file or hide the reference in Project explorer.";
                    return;
                }
            }
            if (icons?.Selected is Guid id)
            {
                try
                {
                    _customImage = await icons.LoadAsync(id, token);
                    IconStatus = $"Custom icon · {icons.Creator}";
                }
                catch (Exception error) when (IsImageFailure(error))
                {
                    IconStatus = "Custom icon unavailable. Showing built-in preview. Check the original managed file.";
                }
                if (token.IsCancellationRequested) return;
            }
            var labels = project.Labels;
            try
            {
                _layout = await Task.Run(() => MapLabelLayout.Prepare(labels, theme, bounds.Projection, renderer, token), token);
            }
            catch (Exception error) when (IsLabelFailure(error))
            {
                _layout = null;
                LabelWarning = project.Layers.Labels.Draw ? LabelsUnavailable : null;
            }
            if (token.IsCancellationRequested) return;
            _bounds = bounds;
            _scene = map;
            _landmarkRoute = map.LandmarkRoute(project);
            SavedLandmarks = project.Landmarks;
            SavedMinimaps = project.Minimaps;
            if (!SavedMinimaps.IsEmpty) SelectedMinimap = SavedMinimaps[^1];
            if (!ShowIntroCamera && !SavedLandmarks.IsEmpty) RestoreHighlight();
            CanEditStroke = !readOnly;
            await (ShowIntroCamera ? PreviewCameraAsync() : FitAsync());
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ArgumentException error) { Status = error.Message; }
    }

    public Task ResizeAsync(FrameSize size)
    {
        if (size == Size || size.Width <= 0 || size.Height <= 0) return Task.CompletedTask;
        Size = size;
        if (ShowIntroCamera) return PreviewCameraAsync();
        return _fitted ? FitAsync() : RefreshAsync();
    }

    public Task FitAsync()
    {
        LeaveCameraPreview();
        if (_bounds == null || Size == default) return Task.CompletedTask;
        Camera = _bounds.Fit(Size);
        _fitted = true;
        _views.Record(new(default, true));
        return RefreshAsync();
    }

    public Task PanAsync(double dx, double dy, bool continueDrag = false)
    {
        if (_scene == null || Size == default) return Task.CompletedTask;
        if (dx == 0 && dy == 0) return RefreshAsync();
        var moved = new FrameTransform(Camera, Size).Pan(dx, dy);
        LeaveCameraPreview();
        Camera = moved;
        _fitted = false;
        _views.Record(new(Camera, false), continueDrag);
        return RefreshAsync();
    }

    public Task ZoomAsync(PixelPoint anchor, double factor)
    {
        if (_bounds == null || Size == default) return Task.CompletedTask;
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        double fit = _bounds.Fit(Size).MetresPerPixel;
        double scale = Math.Clamp(Camera.MetresPerPixel / factor, fit / MaximumZoom, fit / MinimumZoom);
        if (scale == Camera.MetresPerPixel) return Task.CompletedTask;
        var zoomed = new FrameTransform(Camera, Size).ZoomAt(anchor, scale);
        LeaveCameraPreview();
        Camera = zoomed;
        _fitted = false;
        _views.Record(new(Camera, false));
        return RefreshAsync();
    }

    // UI-thread requests overwrite the pending camera. Only one native render
    // runs at a time, even during continuous dragging or window resizing.
    private Task RefreshAsync()
    {
        if (_lifetime.IsCancellationRequested) return Task.CompletedTask;
        _pending = true;
        if (!_checkingLabels && _rendering.IsCompleted) _rendering = RenderLoopAsync(_lifetime.Token);
        return _rendering;
    }

    private async Task RenderLoopAsync(CancellationToken token)
    {
        while (_pending && !token.IsCancellationRequested)
        {
            _pending = false;
            var size = Size;
            var camera = Camera;
            var scene = _scene!;
            double progress = ProgressPercent;
            int? frame = PreviewFrame;
            var theme = ProjectTheme.Current;
            var layout = _layout;
            var icon = _customImage;
            var highlight = _highlight;
            try
            {
                var (bitmap, warning, renderedScene) = await RenderAsync(layout, theme, Margins, token);
                if (token.IsCancellationRequested) return;
                if (size != Size || camera != Camera || !ReferenceEquals(scene, _scene) || layout != _layout ||
                    theme != ProjectTheme.Current || renderedScene.Scene.Display != project.Layers ||
                    icon != _customImage || highlight != _highlight || progress != ProgressPercent || frame != PreviewFrame) continue;
                _scene = renderedScene;
                Publish(bitmap, warning);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (AttributionException error)
            {
                Pause();
                Image = null;
                LabelWarning = null;
                Status = error.Message;
            }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException
                or OverflowException or OutOfMemoryException)
            {
                Pause();
                Status = "Could not draw the map. Try Fit or reduce the window size.";
            }
        }
    }

    private Task<(BitmapSource Image, string? Warning, RouteOnlyMap Scene)> RenderAsync(MapLabelLayout? layout, MapTheme theme,
        SafeMargins margins, CancellationToken token)
    {
        var scene = _scene!.WithCredits(SourceCredits.Capture(project));
        var camera = Camera;
        var size = Size;
        var display = project.Layers;
        var icon = _customImage;
        var bounds = _bounds!;
        var output = _output;
        int? frame = PreviewFrame;
        var highlight = _highlight;
        var landmarks = project.Landmarks;
        double manualMetres = highlight?.Occurrence.DistanceMetres ?? _manualPercent / 100 * scene.TotalMetres;
        return Task.Run(() =>
        {
            var styled = scene.WithStyle(theme, display, token);
            var evaluated = frame is int index
                ? new IntroSnapshot(output, styled, bounds, layout, margins, icon,
                    landmarks).EvaluatePreview(index, size, token)
                : new EvaluatedFrame(styled.Scene, camera, size,
                    styled.At(0, manualMetres, camera, size, layout, margins,
                        highlight == null ? [] : [new(highlight)], icon, token, highlight != null));
            var image = PreviewBitmap.Render(renderer, evaluated.Scene, evaluated.Camera, evaluated.Size,
                evaluated.State, out var fonts, token);
            string? warning = !display.Labels.Draw ? null :
                layout == null ? LabelsUnavailable : DescribeLabels(layout, fonts, margins.Title(size));
            return (image, warning, styled);
        }, token);
    }

    private void Publish(BitmapSource image, string? warning)
    {
        Image = image;
        LabelWarning = warning;
        Status = $"EPSG {_bounds!.Projection.TargetEpsg}   •   {Camera.MetresPerPixel:G4} m/px";
    }

    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested) return;
        SetLayerDrag(false);
        Pause();
        _lifetime.Cancel();
        _lifetime.Dispose();
        Image = null;
    }
}
