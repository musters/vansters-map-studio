using System;
using System.Collections.Immutable;
using System.Threading;

namespace VanstersMapStudio.Core.Rendering;

public readonly record struct EvaluatedFrame(FrameScene Scene, FrameCamera Camera, FrameSize Size, FrameState State);

// Capture prepared, immutable project values. Seeking shares the projected route
// and measured labels without retaining the editor, renderer or previous frame.
public sealed class IntroSnapshot
{
    private readonly RouteOnlyMap _map;
    private readonly RouteBounds _bounds;
    private readonly MapLabelLayout? _labels;
    private readonly SafeMargins _margins;
    private readonly IconImage? _icon;
    private readonly ImmutableArray<Landmark> _landmarks;
    public IntroSchedule Schedule { get; }
    public FrameSize OutputSize { get; }

    public IntroSnapshot(ProjectOutput output, RouteOnlyMap map, RouteBounds bounds,
        MapLabelLayout? labels, SafeMargins margins, IconImage? icon = null,
        ImmutableArray<Landmark> landmarks = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(margins);
        Schedule = output.Schedule ?? throw new ArgumentException("An intro needs at least four frames.", nameof(output));
        OutputSize = output.Preset.IntroSize;
        _map = map;
        _bounds = bounds;
        _labels = labels;
        _margins = margins;
        _icon = icon;
        _landmarks = landmarks.IsDefault ? [] : landmarks;
    }

    // The caller can reuse one packed BGRA buffer. Only consume it on success.
    public FontManifest RenderOutput(IFrameRenderer renderer, int frameIndex, Span<byte> destination,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(renderer);
        if (destination.Length != OutputSize.ByteCount)
            throw new ArgumentException("Supply one packed BGRA frame at the intro preset size.", nameof(destination));
        var frame = Evaluate(frameIndex, token);
        var fonts = renderer.Render(frame.Scene, frame.Camera, frame.Size, frame.State, destination, token);
        token.ThrowIfCancellationRequested();
        return fonts;
    }

    public EvaluatedFrame Evaluate(int frameIndex, CancellationToken token = default) =>
        EvaluateAt(frameIndex, OutputSize, token);

    // Viewport dimensions apply only to this call, even when rendering the same index again.
    public EvaluatedFrame EvaluatePreview(int frameIndex, FrameSize size, CancellationToken token = default) =>
        EvaluateAt(frameIndex, size, token);

    private EvaluatedFrame EvaluateAt(int frameIndex, FrameSize size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _ = size.ByteCount;
        var camera = Schedule.CameraAt(frameIndex, _bounds, size);
        // A rounded display percentage can cross a segment boundary at a gap.
        double metres = Schedule.DistanceAt(frameIndex, _map.TotalMetres);
        var state = _map.At(frameIndex, metres, camera, size, _labels, _margins,
            VisibleAt(metres, token), _icon, token);
        return new(_map.Scene, camera, size, state);
    }

    private ImmutableArray<VisibleLandmark> VisibleAt(double metres, CancellationToken token)
    {
        if (_landmarks.IsEmpty) return [];
        var visible = ImmutableArray.CreateBuilder<VisibleLandmark>();
        foreach (var item in _landmarks)
        {
            token.ThrowIfCancellationRequested();
            // Repeated visits can share a position and gap endpoints can share a distance.
            if (item.Occurrence.DistanceMetres <= metres) visible.Add(new(item));
        }
        return visible.ToImmutable();
    }
}
