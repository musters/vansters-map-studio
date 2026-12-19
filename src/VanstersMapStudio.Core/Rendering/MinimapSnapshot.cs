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
    public Landmark? Landmark { get; }
    public RouteOccurrence Visit { get; }

    public MinimapSnapshot(AdventureProject project, Minimap composition, RouteOnlyMap scene, RouteBounds bounds)
    {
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

    public EvaluatedFrame EvaluatePreview(string name, FrameSize size, CancellationToken token = default)
    {
        var map = _scene.WithStyle(_theme, _layers, token);
        var anchor = Landmark == null ? new VisibleLandmark(Visit.Location, name) : new VisibleLandmark(Landmark);
        return map.MinimapPreview(_bounds, size, Visit.DistanceMetres, anchor, _margins, _halo, token);
    }

    public PixelBounds TitleArea(FrameSize size) => _margins.Title(size);
}
