using System;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core.Rendering;

// Evaluated inputs for one frame. Selection and reveal timing belong to the caller.
public sealed record VisibleLandmark(Wgs84Point Location, string Name)
{
    internal float Opacity { get; init; } = 1;
    internal float Scale { get; init; } = 1;
    public LandmarkStyle Style { get; init; } = new();
    public VisibleLandmark(Landmark item) : this(item.Occurrence.Location, item.Name) => Style = item.Style;
}
public sealed record LandmarkSymbol(MapPoint Position, float SizePixels, Rgba Color, LandmarkIcon Icon)
    : DrawItem(MapLayer.Markers);

// A route-only composition needs no basemap or data provider. Never use it to
// silently discard a selected map whose assets failed verification.
public sealed class RouteOnlyMap
{
    private readonly ProjectProjection _projection;
    private readonly RouteProgress _progress;
    private readonly MapTheme _theme;
    private readonly SourceCredits? _credits;

    public FrameScene Scene { get; }
    public double TotalMetres => _progress.Distances.TotalMetres;
    public LandmarkRoute LandmarkRoute(AdventureProject project) => new(project, _projection, _progress.Distances);

    private RouteOnlyMap(ProjectProjection projection, RouteProgress progress, MapTheme theme, FrameScene scene,
        SourceCredits? credits = null)
    {
        _credits = credits;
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
        return new(_projection, _progress, _theme, Scene with { Layers = layers }, _credits);
    }

    public RouteOnlyMap WithReference(ImmutableArray<ImmutableArray<MapPoint>> parts, CancellationToken token = default)
    {
        const float width = 4;
        var color = new Rgba(88, 198, 229);
        var layers = Scene.Layers.ToBuilder();
        // WithBaseMap keeps the optional raster in the final slot for replacement.
        var raster = layers[^1] as MapRaster;
        if (raster != null) layers.RemoveAt(layers.Count - 1);
        foreach (var points in parts)
        {
            token.ThrowIfCancellationRequested();
            layers.Add(new RouteStroke(points, color, width, StrokeCap.Round, StrokeJoin.Round)
                { Layer = MapLayer.ReferenceRoute });
        }
        if (raster != null) layers.Add(raster);
        return new(_projection, _progress, _theme, Scene with { Layers = layers.ToImmutable() }, _credits);
    }

    public RouteOnlyMap WithoutOverlay(MapLayer layer)
    {
        if (layer is not (MapLayer.Terrain or MapLayer.ReferenceRoute))
            throw new ArgumentOutOfRangeException(nameof(layer));
        var layers = Scene.Layers.RemoveAll(item => item.Layer == layer);
        return new(_projection, _progress, _theme, Scene with { Layers = layers }, _credits);
    }

    public RouteOnlyMap WithCredits(SourceCredits credits) =>
        credits == _credits ? this : new(_projection, _progress, _theme, Scene, credits);

    public RouteOnlyMap WithStyle(MapTheme theme, LayerSettings display, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(display);
        if (theme == _theme && display == Scene.Display) return this;
        var strokes = Scene.Layers;
        if (theme.Route != _theme.Route || theme.RouteWidthPixels != _theme.RouteWidthPixels ||
            theme.RouteCap != _theme.RouteCap || theme.RouteJoin != _theme.RouteJoin)
        {
            var updated = _progress.CreateBaseStrokes(theme, token).ToBuilder();
            foreach (var layer in Scene.Layers)
            {
                token.ThrowIfCancellationRequested();
                if (layer.Layer != MapLayer.RecordedRoute) updated.Add(layer);
            }
            strokes = updated.ToImmutable();
        }
        return new(_projection, _progress, theme, Scene with
        {
            Background = theme.Background, Layers = strokes, Display = display
        }, _credits);
    }

    public FrameState At(int frameIndex, double metres, FrameCamera camera, FrameSize size,
        MapLabelLayout? labels, SafeMargins margins, ImmutableArray<VisibleLandmark> landmarks,
        IconImage? icon = null, CancellationToken token = default, bool highlightLandmark = false)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        if (landmarks.IsDefault) throw new ArgumentException("Initialize the landmark list.", nameof(landmarks));
        var items = _progress.WithActivityMarker(metres, _theme, token, icon);
        // Keep the moving icon intact as it passes over a landmark.
        int activityIndex = items.Length - 1;
        if (labels != null && Scene.Display.Labels.Draw)
            items = items.AddRange(labels.At(camera, size, margins, token, _theme.Text));
        if (_credits?.ForFrame(Scene.Display, icon != null && !highlightLandmark, margins, _theme.LabelFont) is { } block)
            items = items.Add(block);
        if (landmarks.IsEmpty) return new(frameIndex, items);

        var result = items.ToBuilder();
        var activity = result[activityIndex];
        result.RemoveAt(activityIndex);
        AddLandmarks(result, landmarks, camera, size, labels?.HaloPixels ?? 0, token);
        if (!highlightLandmark) result.Add(activity);
        return new(frameIndex, result.ToImmutable());
    }

    internal EvaluatedFrame MinimapPreview(FrameCamera camera, FrameSize size, double metres, VisibleLandmark anchor,
        SafeMargins margins, int haloPixels, MinimapLayout layout, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        // The stroke follows recorded distance. At a gap the chosen symbol can be on either endpoint.
        var items = _progress.Travelled(metres, _theme, token).ToBuilder();
        AddLandmarks(items, [anchor], camera, size, haloPixels, token, layout);
        var panel = new MinimapPanel(layout, layout.Content(size, margins),
            _credits ?? throw new AttributionException("Capture minimap sources before rendering."), margins, _theme.LabelFont);
        if (panel.RequiredCredit(Scene.Display) is { } block) items.Add(block);
        return new(Scene with { Panel = panel }, camera, size, new(0, items.ToImmutable()));
    }

    private void AddLandmarks(ImmutableArray<DrawItem>.Builder result, ImmutableArray<VisibleLandmark> landmarks,
        FrameCamera camera, FrameSize size, int haloPixels, CancellationToken token, MinimapLayout? panel = null)
    {
        var transform = new FrameTransform(camera, size);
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
            var style = landmark.Style;
            style.Validate();
            var color = style.Color ?? _theme.Landmark;
            color = color with { A = (byte)MathF.Round(color.A * landmark.Opacity) };
            result.Add(new LandmarkSymbol(anchor, _theme.StarSizePixels * landmark.Scale, color, style.Icon));
            if (panel?.Labels == MinimapLabels.None) continue;
            var pixel = transform.WorldToScreen(anchor);
            string text = style.Description.Length == 0 || panel?.Labels == MinimapLabels.Name
                ? landmark.Name : landmark.Name + "\n" + style.Description;
            double height = lineHeight * (1 + text.AsSpan().Count('\n'));
            double top = pixel.Y >= height + clearance ? pixel.Y - height : pixel.Y + labelGapPixels;
            var origin = transform.ScreenToWorld(new(pixel.X + clearance + style.OffsetX, top + style.OffsetY));
            result.Add(new MapText(origin, text, _theme.LabelFont, _theme.Text)
            {
                HaloPixels = haloPixels, Opacity = landmark.Opacity,
                AutoPlacementGap = panel != null && style.OffsetX == 0 && style.OffsetY == 0 ? clearance : null
            });
        }
    }
}
