using System;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;

namespace VanstersMapStudio.Tests;

public sealed class FrameRendererTests(ITestOutputHelper output)
{
    private readonly IFrameRenderer _renderer = new Direct2DFrameRenderer();

    [Theory]
    [InlineData(960, 720, 1)]
    [InlineData(3840, 2160, 3)]
    public void RendersSyntheticMapAndLabelAtExactOutputSize(int width, int height, int scale)
    {
        var (scene, camera, state) = RenderingScene.Create(scale);
        var size = new FrameSize(width, height);
        var first = new byte[size.ByteCount];
        var repeat = new byte[size.ByteCount];
        Assert.Equal(width * height * 4, first.Length);
        _renderer.Render(scene, camera, size, state, first);
        _renderer.Render(scene, camera, size, state, repeat);
        Assert.True(Accuracy.ChannelsMatch(first, repeat, Accuracy.RenderChannel));

        byte[] Pixel(int x, int y)
        {
            int i = (height / 2 - y * scale) * size.Stride + (width / 2 + x * scale) * 4;
            return [first[i + 2], first[i + 1], first[i], first[i + 3]];
        }
        Assert.True(Accuracy.ChannelsMatch([32, 38, 37, 255], Pixel(-400, 0), Accuracy.RenderChannel));
        Assert.True(Accuracy.ChannelsMatch([48, 75, 85, 255], Pixel(400, 0), Accuracy.RenderChannel));
        Assert.True(Accuracy.ChannelsMatch(ReferenceData.RouteRed, Pixel(-300, -180), Accuracy.RenderChannel));
        Assert.True(Accuracy.ChannelsMatch([133, 133, 133, 255], Pixel(120, 40), Accuracy.RenderChannel));

        // Compare the same layer stack with text removed. All changed pixels must
        // lie inside the expected label box, with both solid and antialiased ink.
        _renderer.Render(scene, camera, size, state with { Foreground = [state.Foreground[0]] }, repeat);
        int solid = 0, edges = 0;
        for (int i = 0; i < first.Length; i += 4)
        {
            if (first[i + 2] == repeat[i + 2])
                continue;
            int x = i % size.Stride / 4 - width / 2;
            int y = height / 2 - i / size.Stride;
            Assert.InRange(x, -380 * scale, -40 * scale);
            Assert.InRange(y, 250 * scale, 300 * scale);
            if (Math.Abs(first[i + 2] - 245) <= Accuracy.RenderChannel)
                solid++;
            else
                edges++;
        }
        output.WriteLine($"{width} x {height}: {solid} solid text pixels, {edges} edge pixels");
        Assert.True(solid > 500 * scale * scale);
        Assert.True(edges > 100 * scale);
    }

    [Fact]
    public void CameraOffsetIsAppliedBeforeRoundingToSinglePrecision()
    {
        var size = new FrameSize(64, 64);
        var pixels = new byte[size.ByteCount];
        var center = RenderingScene.Center;
        var camera = new FrameCamera(center, 0.01);
        var stroke = new RouteStroke([RenderingScene.At(-0.2, 0.1), RenderingScene.At(0.2, 0.1)],
            new Rgba(255, 255, 255), 2);
        var scene = new FrameScene(default, [stroke]);
        var state = new FrameState(0, []);

        _renderer.Render(scene, camera, size, state, pixels);
        Assert.Equal(255, pixels[22 * size.Stride + 32 * FrameSize.BytesPerPixel + 3]);
        Assert.Equal(0, pixels[32 * size.Stride + 32 * FrameSize.BytesPerPixel + 3]);
        _renderer.Render(scene, camera with { Center = RenderingScene.At(0, 0.1) }, size, state, pixels);
        Assert.Equal(0, pixels[22 * size.Stride + 32 * FrameSize.BytesPerPixel + 3]);
        Assert.Equal(255, pixels[32 * size.Stride + 32 * FrameSize.BytesPerPixel + 3]);
    }

    [Fact]
    public void RejectsBadBuffersAndCancellationBeforeWriting()
    {
        var (scene, camera, state) = RenderingScene.Create(1);
        var size = new FrameSize(32, 32);
        var pixels = new byte[size.ByteCount];
        Assert.Throws<ArgumentException>(() => _renderer.Render(scene, camera, size, state, new byte[1]));
        Assert.Throws<OverflowException>(() => _renderer.Render(scene, camera, new(int.MaxValue, 2), state, pixels));
        Assert.Throws<ArgumentOutOfRangeException>(() => _renderer.Render(scene, camera with { MetresPerPixel = 0 }, size, state, pixels));
        Assert.Throws<OperationCanceledException>(() => _renderer.Render(scene, camera, size, state, pixels, new CancellationToken(true)));
        Assert.All(pixels, value => Assert.Equal(0, value));
    }

    [Fact]
    public void FailedBatchReleasesNativeResourcesAndCanRenderAgain()
    {
        var (scene, camera, state) = RenderingScene.Create(1);
        var invalid = new MapRaster(new(0, 1), new(1, 0), new FrameSize(2, 2), [0]);
        var size = new FrameSize(64, 64);
        var pixels = new byte[size.ByteCount];
        Assert.Throws<ArgumentException>(() => _renderer.Render(scene, camera, size,
            state with { Foreground = state.Foreground.Add(invalid) }, pixels));
        Assert.All(pixels, value => Assert.Equal(0, value));
        _renderer.Render(new FrameScene(new Rgba(255, 0, 0, 128), []), camera, size, new(0, []), pixels);
        Assert.True(Accuracy.ChannelsMatch([0, 0, 128, 128], pixels.AsSpan(0, 4), Accuracy.CompositeChannel));
    }

    [Fact]
    public async Task SameRendererCanServeIndependentWorkers()
    {
        var (scene, camera, state) = RenderingScene.Create(1);
        var size = new FrameSize(960, 720);
        byte[] Render()
        {
            var pixels = new byte[size.ByteCount];
            _renderer.Render(scene, camera, size, state, pixels);
            return pixels;
        }

        var pair = await Task.WhenAll(Task.Run(Render), Task.Run(Render));
        Assert.True(Accuracy.ChannelsMatch(pair[0], pair[1], Accuracy.RenderChannel));
    }
}
