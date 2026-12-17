using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class LayerColorViewModel(string name, Rgba initial, Func<bool> canEdit, Action<Rgba> apply)
    : ObservableObject
{
    public string Name => name;
    private static string Hex(Rgba color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    private string _swatch = Hex(initial);
    public string Swatch { get => _swatch; private set => SetProperty(ref _swatch, value); }
    private string? _error;
    public string? Error { get => _error; private set => SetProperty(ref _error, value); }

    private string _text = Hex(initial);
    public string Text
    {
        get => _text;
        set
        {
            if (!canEdit() || !SetProperty(ref _text, value)) return;
            var digits = value.AsSpan();
            if (digits.StartsWith("#")) digits = digits[1..];
            if (digits.Length != 6 || !int.TryParse(digits, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out int rgb))
            {
                Error = "Use #RRGGBB. Color unchanged.";
                return;
            }
            Error = null;
            var color = new Rgba((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, initial.A);
            if (Swatch == Hex(color)) return;
            apply(color);
            Swatch = Hex(color);
        }
    }
}

public sealed class LayerRowViewModel(string name, LayerDisplay initial, Func<bool> canEdit,
    Action<LayerDisplay> apply, params ImmutableArray<LayerColorViewModel> colors) : ObservableObject
{
    public string Name => name;
    public ImmutableArray<LayerColorViewModel> Colors => colors;

    private bool _visible = initial.Visible;
    public bool Visible
    {
        get => _visible;
        set
        {
            if (canEdit() && SetProperty(ref _visible, value)) apply(new(value, Opacity));
        }
    }

    private int _opacity = initial.OpacityPercent;
    public int Opacity
    {
        get => _opacity;
        set
        {
            if (!canEdit() || value is < 0 or > 100) return;
            if (SetProperty(ref _opacity, value)) apply(new(Visible, value));
        }
    }
}

public sealed partial class MapViewportViewModel
{
    public string LayerHelp => readOnly ? "Read-only project. Layer settings are locked." :
        "Close the map and save the project to keep changes.";

    public ImmutableArray<LayerRowViewModel> LayerRows
    {
        get => field.IsDefault ? field = CreateLayerRows() : field;
    }

    private ImmutableArray<LayerRowViewModel> CreateLayerRows()
    {
        var layers = project.Layers;
        return [
            new("Labels", layers.Labels, CanEdit, d => Change(project.Layers with { Labels = d }),
                Color("Text", t => t.Text, (o, c) => o with { Text = c })),
            new("Markers", layers.Markers, CanEdit, d => Change(project.Layers with { Markers = d }),
                Color("Built-in", t => t.Activity, (o, c) => o with { Activity = c })),
            new("Recorded route", layers.RecordedRoute, CanEdit, d => Change(project.Layers with { RecordedRoute = d }),
                Color("Route", t => t.Route, (o, c) => o with { Route = c }),
                Color("Progress", t => t.Progress, (o, c) => o with { Progress = c })),
            new("Background", layers.Background, CanEdit, d => Change(project.Layers with { Background = d }),
                Color("Fill", t => t.Background, (o, c) => o with { Background = c }))
        ];

        bool CanEdit() => CanEditStroke && !_lifetime.IsCancellationRequested;

        void Change(LayerSettings settings)
        {
            project.SetLayers(settings);
            _scene = _scene! with { Display = settings };
            if (Size != default) _ = RefreshAsync();
        }

        LayerColorViewModel Color(string name, Func<MapTheme, Rgba> read,
            Func<ThemeOverrides, Rgba?, ThemeOverrides> write) =>
            new(name, read(ProjectTheme.Current), CanEdit, color =>
            {
                ProjectTheme.SetOverrides(write(ProjectTheme.Overrides, color == read(ProjectTheme.Defaults) ? null : color));
                if (Size != default) _ = RefreshAsync();
            });
    }

    // Work on the render thread. Copy stroke records only on style changes and
    // keep the projected vertices shared with the progress geometry.
    private static FrameScene StyleScene(FrameScene scene, MapTheme theme, CancellationToken token)
    {
        if (scene.Background != theme.Background) scene = scene with { Background = theme.Background };
        ImmutableArray<DrawItem>.Builder? items = null;
        for (int i = 0; i < scene.Layers.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (scene.Layers[i] is not RouteStroke { Layer: MapLayer.RecordedRoute } stroke ||
                (stroke.Color == theme.Route && stroke.WidthPixels == theme.RouteWidthPixels &&
                 stroke.Cap == theme.RouteCap && stroke.Join == theme.RouteJoin)) continue;
            items ??= scene.Layers.ToBuilder();
            items[i] = stroke with
            {
                Color = theme.Route, WidthPixels = theme.RouteWidthPixels, Cap = theme.RouteCap, Join = theme.RouteJoin
            };
        }
        return items == null ? scene : scene with { Layers = items.MoveToImmutable() };
    }
}
