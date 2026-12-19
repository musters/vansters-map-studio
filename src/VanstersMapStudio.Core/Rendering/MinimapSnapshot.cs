using System;
using System.Threading;

namespace VanstersMapStudio.Core.Rendering;

// Capture project values before background rendering. The prepared map shares
// projected geometry and verified layer assets with the viewport.
public sealed class MinimapSnapshot
{
    private readonly RouteOnlyMap _scene;
    private readonly RouteBounds _bounds;
    private readonly MapTheme _theme;
    private readonly LayerSettings _layers;
    private readonly SafeMargins _margins;
    private readonly int _halo;
    private readonly MinimapCamera _camera;
    public Landmark? Landmark { get; }
    public RouteOccurrence Visit { get; }

    public MinimapSnapshot(AdventureProject project, Minimap composition, RouteOnlyMap scene, RouteBounds bounds)
    {
        _camera = composition.Camera;
        Landmark = project.LinkedLandmark(composition);
        Visit = Landmark?.Occurrence ?? composition.Visit ?? throw new ArgumentException("Missing route visit.");
        scene.LandmarkRoute(project).ValidateOccurrence(project, Visit);
        _scene = scene.WithCredits(SourceCredits.Capture(project));
        _bounds = bounds;
        _theme = project.Theme.Current;
        _layers = project.Layers;
        _margins = project.Margins;
        _halo = project.Labels.HaloPixels;
    }

    public FrameCamera CameraFor(FrameSize size, MinimapCamera settings)
    {
        settings.Validate();
        const double edgePixels = 1;
        double inset = _layers.Markers.Draw ? _theme.StarSizePixels / 2d + edgePixels : 0;
        int shorter = Math.Min(size.Width, size.Height);
        if (shorter <= 2 * inset)
            throw new ArgumentException("Increase the minimap width and height to fit the landmark symbol.");

        var overview = _bounds.Fit(size, Math.Max(inset, shorter * RouteBounds.DefaultPaddingFraction));
        if (!settings.Local) return overview;

        // At a gap the saved visit may be on the far side of the progress endpoint.
        var anchor = _bounds.Projection.Project(Visit.Location);
        var centered = new FrameCamera(anchor, overview.MetresPerPixel / settings.Zoom);
        double x = Math.Clamp(size.Width * settings.XPercent / 100, inset, size.Width - inset);
        double y = Math.Clamp(size.Height * settings.YPercent / 100, inset, size.Height - inset);
        var camera = new FrameTransform(centered, size).Pan(x - size.Width / 2d, y - size.Height / 2d);
        // On nearly coincident tracks one representable UTM step can span several pixels.
        var actual = new FrameTransform(camera, size).WorldToScreen(anchor);
        double radius = _theme.StarSizePixels / 2d;
        if (_layers.Markers.Draw && (actual.X < radius || actual.X > size.Width - radius ||
            actual.Y < radius || actual.Y > size.Height - radius))
            return centered;
        return camera;
    }

    public EvaluatedFrame EvaluatePreview(string name, FrameSize size, CancellationToken token = default,
        MinimapCamera? camera = null)
    {
        var map = _scene.WithStyle(_theme, _layers, token);
        var anchor = Landmark == null ? new VisibleLandmark(Visit.Location, name) : new VisibleLandmark(Landmark);
        return map.MinimapPreview(CameraFor(size, camera ?? _camera), size, Visit.DistanceMetres,
            anchor, _margins, _halo, token);
    }

    public PixelBounds TitleArea(FrameSize size) => _margins.Title(size);
}
