using System;
using System.Linq;
using System.Threading;
using System.Windows;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class IntroSnapshotTests
{
    private readonly Direct2DFrameRenderer _renderer = new();
    private readonly AdventureProject _project = new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.003, 45), new(-75, 45.001), new(-74.997, 45)]]
    };

    private IntroSnapshot Capture()
    {
        var route = new RouteGeometry(_project);
        var bounds = route.GetBounds()!;
        var theme = _project.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, bounds.Projection, theme, _project.Layers);
        var labels = MapLabelLayout.Prepare(_project.Labels, theme, bounds.Projection, _renderer);
        var icon = new IconImage(new(1, 1), [25, 50, 100, 128]);
        return new(_project.Output, map, bounds, labels, _project.Margins, icon);
    }

    [Fact]
    public void RepeatedSeeksRebuildTheSameStateAndPixelsAcrossAllPhases()
    {
        var preset = new ExportPreset(IntroResolution.UHD, 30000, 1001, 960, 720, ExportPreset.Default.Control);
        _project.SetOutput(15, preset, null, TravelEasing.EaseInOut);
        var size = new FrameSize(640, 360);
        var snapshot = Capture();
        var first = new byte[size.ByteCount];
        var repeat = new byte[size.ByteCount];
        int last = _project.Intro.LastFrameIndex;
        foreach (int index in new[] { 0, 90, 120, 228, 389, 390, last })
        {
            var frame = snapshot.EvaluatePreview(index, size);
            Assert.Equal(index, frame.State.FrameIndex);
            Assert.Equal(size, frame.Size);
            Render(frame, first);
            Render(snapshot.EvaluatePreview(index == 0 ? last : 0, size), repeat);
            Assert.False(Accuracy.ChannelsMatch(first, repeat, Accuracy.RenderChannel));
            var sought = snapshot.EvaluatePreview(index, size);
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
        Assert.Throws<ArgumentOutOfRangeException>(() => snapshot.EvaluatePreview(0, new(0, 360)));
        _project.SetIntroDuration(0.1m);
        Assert.Throws<ArgumentException>(() => Capture());
    }

    [Theory]
    [InlineData(IntroResolution.HD, 1920, 1080)]
    [InlineData(IntroResolution.UHD, 3840, 2160)]
    public void OffscreenOutputUsesPresetPixelsAcrossViewportSizesAndScaling(
        IntroResolution resolution, int width, int height)
    {
        _project.SetOutput(15, new ExportPreset(resolution, 30000, 1001, 1052, 789, ExportPreset.Default.Control));
        var snapshot = Capture();
        var expected = new FrameSize(width, height);
        Assert.Equal(expected, snapshot.OutputSize);
        Assert.Equal(_project.Output.Video.Size, snapshot.OutputSize);
        var pixels = new byte[width * height * 4];
        int index = snapshot.Schedule.HoldFrame;
        var bounds = new RouteGeometry(_project).GetBounds()!;
        var fit = bounds.Fit(expected);
        var centerVertex = bounds.Projection.Project(_project.RouteSegments[0][1]);
        var point = new FrameTransform(fit, expected).WorldToScreen(centerVertex);
        int offset = ((int)point.Y * width + (int)point.X) * 4;
        var red = _project.Theme.Current.Progress;
        var background = _project.Theme.Current.Background;
        _project.SetOutput(10, ExportPreset.Default);
        foreach (var surface in new[] { new ViewportSurface(new Size(640, 480), new DpiScale(1, 1)),
            new ViewportSurface(new Size(801, 501), new DpiScale(1.5, 1.5)),
            new ViewportSurface(new Size(3000, 1500), new DpiScale(2, 2)) })
        {
            var preview = snapshot.EvaluatePreview(index, surface.Frame);
            Assert.Equal(surface.Frame, preview.Size);
            Assert.NotEqual(fit, preview.Camera);
            Array.Clear(pixels);
            var fonts = snapshot.RenderOutput(_renderer, index, pixels);
            Assert.Equal(2, fonts.Labels.Length);
            Assert.True(_project.Margins.Title(expected).Contains(fonts.Labels[0].InkBounds!.Value));
            Assert.True(Accuracy.ChannelsMatch([red.B, red.G, red.R, red.A],
                pixels.AsSpan(offset, 4), Accuracy.RenderChannel));
            Assert.True(Accuracy.ChannelsMatch([background.B, background.G, background.R, background.A],
                pixels.AsSpan(pixels.Length - 4), Accuracy.RenderChannel));
        }
    }

    [Fact]
    public void OffscreenOutputRejectsWrongBuffersInvalidIndicesAndCancellationBeforeWriting()
    {
        var snapshot = Capture();
        int length = snapshot.OutputSize.ByteCount;
        var pixels = new byte[length + 1];
        Array.Fill(pixels, (byte)17);
        Assert.Throws<ArgumentException>(() => snapshot.RenderOutput(_renderer, 0, pixels));
        Assert.Throws<ArgumentException>(() => snapshot.RenderOutput(_renderer, 0, pixels.AsSpan(0, length - 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            snapshot.RenderOutput(_renderer, -1, pixels.AsSpan(0, length)));
        Assert.Throws<OperationCanceledException>(() =>
            snapshot.RenderOutput(_renderer, 0, pixels.AsSpan(0, length), new CancellationToken(true)));
        Assert.False(pixels.AsSpan().ContainsAnyExcept((byte)17));
    }
}
