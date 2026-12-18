using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

// Evaluated inputs for one frame. Selection and reveal timing belong to the caller.
public sealed record VisibleLandmark(Wgs84Point Location, string Name);
public sealed record LandmarkStar(MapPoint Position, float SizePixels, Rgba Color) : DrawItem(MapLayer.Markers);

// A route-only composition needs no basemap or data provider. Never use it to
// silently discard a selected map whose assets failed verification.
public sealed class RouteOnlyMap
{
    private readonly ProjectProjection _projection;
    private readonly RouteProgress _progress;
    private readonly MapTheme _theme;

    public FrameScene Scene { get; }
    public double TotalMetres => _progress.Distances.TotalMetres;

    private RouteOnlyMap(ProjectProjection projection, RouteProgress progress, MapTheme theme, FrameScene scene)
    {
        _projection = projection;
        _progress = progress;
        _theme = theme;
        Scene = scene;
    }

    public static RouteOnlyMap Prepare(RouteGeometry route, ProjectProjection projection, MapTheme theme,
        LayerSettings display, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(display);
        var progress = route.PrepareProgress(projection, theme, token);
        if (progress.BaseStrokes.IsEmpty)
            throw new ArgumentException("The map needs two distinct positions in the same segment.");
        return new(projection, progress, theme, new(theme.Background, progress.BaseStrokes) { Display = display });
    }

    public RouteOnlyMap WithBaseMap(MapRaster raster)
    {
        ArgumentNullException.ThrowIfNull(raster);
        var layers = Scene.Layers;
        layers = layers[^1] is MapRaster ? layers.SetItem(layers.Length - 1, raster) : layers.Add(raster);
        return new(_projection, _progress, _theme, Scene with { Layers = layers });
    }

    public RouteOnlyMap WithStyle(MapTheme theme, LayerSettings display, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(display);
        if (theme == _theme && display == Scene.Display) return this;
        var strokes = Scene.Layers;
        if (theme.Route != _theme.Route || theme.RouteWidthPixels != _theme.RouteWidthPixels ||
            theme.RouteCap != _theme.RouteCap || theme.RouteJoin != _theme.RouteJoin)
        {
            strokes = _progress.CreateBaseStrokes(theme, token);
            if (Scene.Layers[^1] is MapRaster raster) strokes = strokes.Add(raster);
        }
        return new(_projection, _progress, theme, Scene with
        {
            Background = theme.Background, Layers = strokes, Display = display
        });
    }

    public FrameState At(int frameIndex, double metres, FrameCamera camera, FrameSize size,
        MapLabelLayout? labels, SafeMargins margins, ImmutableArray<VisibleLandmark> landmarks,
        IconImage? icon = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        if (landmarks.IsDefault) throw new ArgumentException("Initialize the landmark list.", nameof(landmarks));
        var items = _progress.WithActivityMarker(metres, _theme, token, icon);
        // Keep the moving icon intact as it passes over a landmark.
        int activityIndex = items.Length - 1;
        if (labels != null && Scene.Display.Labels.Draw)
            items = items.AddRange(labels.At(camera, size, margins, token, _theme.Text));
        if (landmarks.IsEmpty) return new(frameIndex, items);

        var transform = new FrameTransform(camera, size);
        var result = items.ToBuilder();
        var activity = result[activityIndex];
        result.RemoveAt(activityIndex);
        const int labelGapPixels = 6;
        float clearance = Math.Max(_theme.StarSizePixels, _theme.ActivitySizePixels) / 2 + labelGapPixels;
        float lineHeight = _theme.LabelFont.SizePixels * 1.5f;
        foreach (var landmark in landmarks)
        {
            token.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(landmark);
            ArgumentException.ThrowIfNullOrWhiteSpace(landmark.Name);
            if (landmark.Name.Length > MapLabels.MaxPlaceLength || landmark.Name.Contains('\0'))
                throw new ArgumentException("Invalid landmark name.", nameof(landmarks));
            var anchor = _projection.Project(landmark.Location);
            result.Add(new LandmarkStar(anchor, _theme.StarSizePixels, _theme.Landmark));
            var pixel = transform.WorldToScreen(anchor);
            double top = pixel.Y >= lineHeight + clearance ? pixel.Y - lineHeight : pixel.Y + labelGapPixels;
            var origin = transform.ScreenToWorld(new(pixel.X + clearance, top));
            result.Add(new MapText(origin, landmark.Name, _theme.LabelFont, _theme.Text)
                { HaloPixels = labels?.HaloPixels ?? 0 });
        }
        result.Add(activity);
        return new(frameIndex, result.ToImmutable());
    }
}
