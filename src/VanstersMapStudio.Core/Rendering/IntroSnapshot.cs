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
    private readonly IntroTiming _timing;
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
        _timing = output.Timing;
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
            VisibleAt(frameIndex, metres, token), _icon, token);
        return new(_map.Scene, camera, size, state);
    }

    private ImmutableArray<VisibleLandmark> VisibleAt(int frameIndex, double metres, CancellationToken token)
    {
        if (_landmarks.IsEmpty) return [];
        var visible = ImmutableArray.CreateBuilder<VisibleLandmark>();
        foreach (var item in _landmarks)
        {
            token.ThrowIfCancellationRequested();
            // Repeated visits can share a position and gap endpoints can share a distance.
            if (item.Occurrence.DistanceMetres > metres) continue;
            var style = item.Style;
            if (style.FadeMilliseconds == 0 && style.ScaleMilliseconds == 0 && style.HoldMilliseconds == 0)
            {
                visible.Add(new(item));
                continue;
            }

            int age = frameIndex - RevealFrame(item.Occurrence.DistanceMetres, frameIndex);
            long fade = _timing.AnimationFrames(style.FadeMilliseconds);
            long scale = _timing.AnimationFrames(style.ScaleMilliseconds);
            long hold = _timing.AnimationFrames(style.HoldMilliseconds);
            long exit = Math.Max(fade, scale) + hold;
            // The reveal frame takes the first step. A zero hold keeps the landmark indefinitely.
            float opacity = Ramp(age, fade);
            if (hold > 0 && age >= exit)
            {
                long remaining = exit + fade - age - 1;
                if (remaining <= 0) continue;
                opacity = (float)remaining / fade;
            }
            visible.Add(new(item) { Opacity = opacity, Scale = Ramp(age, scale) });
        }
        return visible.ToImmutable();
    }

    private static float Ramp(int age, long duration) => age >= duration ? 1 : (age + 1f) / duration;

    // Find the first qualifying integer frame using the same eased distances as the stroke.
    private int RevealFrame(double threshold, int upper)
    {
        int lower = 0;
        while (lower < upper)
        {
            int middle = lower + (upper - lower) / 2;
            if (Schedule.DistanceAt(middle, _map.TotalMetres) < threshold) lower = middle + 1;
            else upper = middle;
        }
        return lower;
    }
}
