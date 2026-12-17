using System;
using System.Linq;
using System.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class IntroSnapshotTests
{
    private readonly Direct2DFrameRenderer _renderer = new();
    private readonly AdventureProject _project = new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.003, 45), new(-75, 45.001), new(-74.997, 45)]]
    };

    private IntroSnapshot Capture(FrameSize? size = null)
    {
        var route = new RouteGeometry(_project);
        var bounds = route.GetBounds()!;
        var theme = _project.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, _project.Layers);
        var labels = MapLabelLayout.Prepare(_project.Labels, theme, bounds.Projection, _renderer);
        var icon = new IconImage(new(1, 1), [25, 50, 100, 128]);
        return new(_project.Output, map, bounds, labels, _project.Margins, icon, size);
    }

    [Fact]
    public void RepeatedSeeksRebuildTheSameStateAndPixelsAcrossAllPhases()
    {
        var preset = new ExportPreset(IntroResolution.UHD, 30000, 1001, 960, 720, ExportPreset.Default.Control);
        _project.SetOutput(15, preset, null, TravelEasing.EaseInOut);
        var size = new FrameSize(640, 360);
        var snapshot = Capture(size);
        var first = new byte[size.ByteCount];
        var repeat = new byte[size.ByteCount];
        int last = _project.Intro.LastFrameIndex;
        foreach (int index in new[] { 0, 90, 120, 228, 389, 390, last })
        {
            var frame = snapshot.Evaluate(index);
            Assert.Equal(index, frame.State.FrameIndex);
            Assert.Equal(size, frame.Size);
            Render(frame, first);
            Render(snapshot.Evaluate(index == 0 ? last : 0), repeat);
            Assert.False(Accuracy.ChannelsMatch(first, repeat, Accuracy.RenderChannel));
            var sought = snapshot.Evaluate(index);
            Assert.Same(frame.Scene, sought.Scene);
            Assert.Equal(frame.Camera, sought.Camera);
            Assert.True(frame.State.Foreground.SequenceEqual(sought.State.Foreground));
            Render(sought, repeat);
            int worst = 0, offset = 0;
            for (int i = 0; i < first.Length; i++)
            {
                int difference = Math.Abs(first[i] - repeat[i]);
                if (difference <= worst) continue;
                worst = difference;
                offset = i;
            }
            Assert.True(worst <= Accuracy.RenderChannel,
                $"Frame {index} differed by {worst} at ({offset % size.Stride / 4}, {offset / size.Stride}), channel {offset % 4}.");
        }

        void Render(EvaluatedFrame frame, byte[] pixels) =>
            _renderer.Render(frame.Scene, frame.Camera, frame.Size, frame.State, pixels);
    }

    [Fact]
    public void EditsOnlyAffectNewSnapshots()
    {
        var snapshot = Capture();
        var before = snapshot.Evaluate(228);
        _project.SetIntroDuration(5);
        _project.SetLayers(_project.Layers with { Labels = new(false, 100) });
        _project.SetLabels(_project.Labels with { Title = "Changed" });
        _project.SetMargins(new(20, 10));

        var after = snapshot.Evaluate(228);
        Assert.Equal(new FrameSize(1920, 1080), after.Size);
        Assert.True(after.Scene.Display.Labels.Draw);
        Assert.Contains(after.State.Foreground.OfType<MapText>(), label => label.Text == "Lake");
        Assert.NotNull(Assert.Single(after.State.Foreground.OfType<ActivityMarker>()).Image);
        Assert.True(before.State.Foreground.SequenceEqual(after.State.Foreground));
        var updated = Capture();
        Assert.False(updated.Evaluate(0).Scene.Display.Labels.Draw);
        Assert.Throws<ArgumentOutOfRangeException>(() => updated.Evaluate(228));
    }

    [Fact]
    public void RejectsInvalidFramesAndCancellationWithoutAffectingTheNextSeek()
    {
        var snapshot = Capture();
        Assert.Throws<ArgumentOutOfRangeException>(() => snapshot.Evaluate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => snapshot.Evaluate(snapshot.Schedule.FrameCount));
        Assert.Throws<OperationCanceledException>(() => snapshot.Evaluate(0, new CancellationToken(true)));
        Assert.Equal(0, snapshot.Evaluate(0).State.FrameIndex);
        Assert.Throws<ArgumentOutOfRangeException>(() => Capture(new(0, 360)));
        _project.SetIntroDuration(0.1m);
        Assert.Throws<ArgumentException>(() => Capture());
    }
}
