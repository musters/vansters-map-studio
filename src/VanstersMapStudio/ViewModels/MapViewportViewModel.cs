using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class MapViewportViewModel(RouteGeometry route, MapTheme theme, IFrameRenderer renderer)
    : ObservableObject, IDisposable
{
    private const double MaximumZoom = 4096;
    private const double MinimumZoom = 1d / 16;
    private const double BitmapDpi = 96;
    private readonly CancellationTokenSource _lifetime = new();
    private RouteBounds? _bounds;
    private FrameScene? _scene;
    private bool _fitted = true;
    private bool _pending;
    private Task _rendering = Task.CompletedTask;
    private BitmapSource? _image;
    private string _status = "Preparing route…";
    public BitmapSource? Image { get => _image; private set => SetProperty(ref _image, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public FrameCamera Camera { get; private set; }
    public FrameSize Size { get; private set; }

    public async Task LoadAsync()
    {
        var token = _lifetime.Token;
        try
        {
            var (bounds, scene) = await Task.Run(() =>
            {
                var extent = route.GetBounds(token: token)
                    ?? throw new ArgumentException("No route locations are available.");
                var strokes = route.CreateStrokes(extent.Projection, theme.Route, theme.RouteWidthPixels, token);
                if (strokes.IsEmpty)
                    throw new ArgumentException("The map needs at least two points in the same segment.");
                return (extent, new FrameScene(theme.Background, [.. strokes]));
            }, token);
            if (token.IsCancellationRequested) return;
            _bounds = bounds;
            _scene = scene;
            await FitAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ArgumentException error) { Status = error.Message; }
    }

    public Task ResizeAsync(FrameSize size)
    {
        if (size == Size || size.Width <= 0 || size.Height <= 0) return Task.CompletedTask;
        Size = size;
        return _fitted ? FitAsync() : RefreshAsync();
    }

    public Task FitAsync()
    {
        if (_bounds == null || Size == default) return Task.CompletedTask;
        Camera = _bounds.Fit(Size);
        _fitted = true;
        return RefreshAsync();
    }

    public Task PanAsync(double dx, double dy)
    {
        if (_scene == null || Size == default) return Task.CompletedTask;
        Camera = new FrameTransform(Camera, Size).Pan(dx, dy);
        _fitted = false;
        return RefreshAsync();
    }

    public Task ZoomAsync(PixelPoint anchor, double factor)
    {
        if (_bounds == null || Size == default) return Task.CompletedTask;
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        double fit = _bounds.Fit(Size).MetresPerPixel;
        double scale = Math.Clamp(Camera.MetresPerPixel / factor, fit / MaximumZoom, fit / MinimumZoom);
        if (scale == Camera.MetresPerPixel) return Task.CompletedTask;
        Camera = new FrameTransform(Camera, Size).ZoomAt(anchor, scale);
        _fitted = false;
        return RefreshAsync();
    }

    // UI-thread requests overwrite the pending camera. Only one native render
    // runs at a time, even during continuous dragging or window resizing.
    private Task RefreshAsync()
    {
        if (_lifetime.IsCancellationRequested) return Task.CompletedTask;
        _pending = true;
        if (_rendering.IsCompleted) _rendering = RenderLoopAsync(_lifetime.Token);
        return _rendering;
    }

    private async Task RenderLoopAsync(CancellationToken token)
    {
        while (_pending && !token.IsCancellationRequested)
        {
            _pending = false;
            var size = Size;
            var camera = Camera;
            try
            {
                var bitmap = await Task.Run(() => Render(size, camera, token), token);
                if (token.IsCancellationRequested) return;
                if (size != Size) continue;
                Image = bitmap;
                Status = $"EPSG {_bounds!.Projection.TargetEpsg}   •   {camera.MetresPerPixel:G4} m/px";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException
                or OverflowException or OutOfMemoryException)
            {
                Status = "Could not draw the map. Try Fit or reduce the window size.";
            }
        }
    }

    private BitmapSource Render(FrameSize size, FrameCamera camera, CancellationToken token)
    {
        var pixels = ArrayPool<byte>.Shared.Rent(size.ByteCount);
        try
        {
            renderer.Render(_scene!, camera, size, new FrameState(0, []), pixels.AsSpan(0, size.ByteCount), token);
            token.ThrowIfCancellationRequested();
            var bitmap = BitmapSource.Create(size.Width, size.Height, BitmapDpi, BitmapDpi,
                PixelFormats.Pbgra32, null, pixels, size.Stride);
            bitmap.Freeze();
            return bitmap;
        }
        finally { ArrayPool<byte>.Shared.Return(pixels, clearArray: true); }
    }

    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested) return;
        _lifetime.Cancel();
        _lifetime.Dispose();
        Image = null;
    }
}
