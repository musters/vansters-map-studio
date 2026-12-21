using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core.Geography;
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

    internal Func<LayerRowViewModel, Task<bool>>? PrepareShow { get; init; }
    internal Task VisibilityChange { get; private set; } = Task.CompletedTask;
    private bool _visible = initial.Visible;
    public bool Visible
    {
        get => _visible;
        set
        {
            if (!canEdit() || !SetProperty(ref _visible, value)) return;
            if (value && PrepareShow != null) VisibilityChange = ShowAsync(PrepareShow);
            else apply(new(value, Opacity));
        }
    }

    private async Task ShowAsync(Func<LayerRowViewModel, Task<bool>> prepare)
    {
        if (await prepare(this) && canEdit()) apply(new(true, Opacity));
        else SetProperty(ref _visible, false, nameof(Visible));
    }

    public string? Error { get => field; internal set => SetProperty(ref field, value); }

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
    internal AdventureProject.History? EditHistory { get; init; }
    public void SetLayerDrag(bool active) => EditHistory?.SetLayerDrag(active);

    public string LayerHelp => readOnly ? "Read-only project. Layer settings are locked." :
        (project.ReferenceAssetId != null && project.ReferencePermission == null
            ? "Choose Review reference in Project explorer to enable reference controls. " : "") +
        "Required credits stay visible at 0% opacity and with Labels off. Hide a layer to exclude it. Close the map to save or use Edit → Undo project edit.";

    private async Task<RouteOnlyMap> LoadOverlayAsync(RouteOnlyMap scene, MapLayer layer,
        ProjectProjection projection, CancellationToken token)
    {
        if (layer == MapLayer.Terrain)
        {
            if (maps == null || project.BaseMap == null)
                throw new InvalidDataException("Open the saved project to verify its map.");
            return scene.WithBaseMap(await maps.LoadAsync(project.BaseMap, token));
        }

        if (references == null || project.ReferenceAssetId is not Guid id)
            throw new InvalidDataException("Open the saved project to verify the reference.");
        var parts = await references.LoadAsync(id, projection, token);
        return await Task.Run(() => scene.WithReference(parts, token), token);
    }

    public ImmutableArray<LayerRowViewModel> LayerRows
    {
        get => field.IsDefault ? field = CreateLayerRows() : field;
    }

    private ImmutableArray<LayerRowViewModel> CreateLayerRows()
    {
        var layers = project.Layers;
        List<LayerRowViewModel> rows = [
            new("Labels", layers.Labels, CanEdit, d => Change(project.Layers with { Labels = d }),
                Color("Text", t => t.Text, (o, c) => o with { Text = c })),
            new("Markers", layers.Markers, CanEdit, d => Change(project.Layers with { Markers = d }),
                Color("Built-in", t => t.Activity, (o, c) => o with { Activity = c })),
            new("Recorded route", layers.RecordedRoute, CanEdit, d => Change(project.Layers with { RecordedRoute = d }),
                Color("Route", t => t.Route, (o, c) => o with { Route = c }),
                Color("Progress", t => t.Progress, (o, c) => o with { Progress = c })),
        ];
        if (project.ReferencePermission != null && project.ReferencePermission == project.ReferenceTerms)
            rows.Add(Overlay("Reference route", MapLayer.ReferenceRoute));
        if (project.BaseMap != null) rows.Add(Overlay("Terrain", MapLayer.Terrain));
        rows.Add(new("Background", layers.Background, CanEdit, d => Change(project.Layers with { Background = d }),
            Color("Fill", t => t.Background, (o, c) => o with { Background = c })));
        return [.. rows];

        LayerRowViewModel Overlay(string name, MapLayer layer)
        {
            LayerRowViewModel row = new(name, layers[layer], CanEdit, display =>
            {
                if (!display.Visible && project.Layers[layer].Visible)
                    _scene = _scene!.WithoutOverlay(layer);
                Change(layer == MapLayer.Terrain ? project.Layers with { Terrain = display }
                    : project.Layers with { ReferenceRoute = display });
            }) { PrepareShow = PrepareAsync };
            return row;

            async Task<bool> PrepareAsync(LayerRowViewModel row)
            {
                var token = _lifetime.Token;
                CanEditStroke = false;
                row.Error = null;
                try
                {
                    var scene = await LoadOverlayAsync(_scene!, layer, _bounds!.Projection, token);
                    token.ThrowIfCancellationRequested();
                    _scene = scene;
                    return true;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
                catch (Exception error) when (IsImageFailure(error))
                {
                    row.Error = $"{name} unavailable. Restore the managed file and check resource limits in Settings.";
                    return false;
                }
                finally { CanEditStroke = !token.IsCancellationRequested; }
            }
        }

        bool CanEdit() => CanEditStroke && !_lifetime.IsCancellationRequested;

        void Change(LayerSettings settings)
        {
            project.SetLayers(settings);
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
}
