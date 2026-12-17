using System;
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
    public IntroSchedule Schedule { get; }
    public FrameSize Size { get; }

    public IntroSnapshot(ProjectOutput output, RouteOnlyMap map, RouteBounds bounds,
        MapLabelLayout? labels, SafeMargins margins, IconImage? icon = null, FrameSize? previewSize = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(margins);
        Schedule = output.Schedule ?? throw new ArgumentException("An intro needs at least four frames.", nameof(output));
        Size = previewSize ?? output.Preset.IntroSize;
        _ = Size.ByteCount;
        _map = map;
        _bounds = bounds;
        _labels = labels;
        _margins = margins;
        _icon = icon;
    }

    public EvaluatedFrame Evaluate(int frameIndex, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var camera = Schedule.CameraAt(frameIndex, _bounds, Size);
        // A rounded display percentage can cross a segment boundary at a gap.
        double metres = Schedule.DistanceAt(frameIndex, _map.TotalMetres);
        var state = _map.At(frameIndex, metres, camera, Size, _labels, _margins, [], _icon, token);
        return new(_map.Scene, camera, Size, state);
    }
}
