using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class GoldenFrameTests
{
    private readonly Direct2DFrameRenderer _renderer = new();

    private IntroSnapshot Capture()
    {
        var fixture = RenderingScene.Create(1).Scene;
        var raster = fixture.Layers.OfType<MapRaster>().Single();
        var path = fixture.Layers.OfType<RouteStroke>().Single();
        var projection = new ProjectProjection(new ProjectGrid(10, Hemisphere.North));
        var project = new AdventureProject("Fixture", AdventureActivity.Hiking, "North Ridge", "Test Lake",
            grid: projection.Grid)
        {
            RouteSegments = [path.Points.Select(projection.Unproject).ToImmutableArray()]
        };
        var route = new RouteGeometry(project);
        var theme = project.Theme.Current;
        var map = RouteOnlyMap.Prepare(route, projection, theme, project.Layers).WithBaseMap(raster);
        var labels = MapLabelLayout.Prepare(project.Labels, theme, projection, _renderer);
        return new(project.Output, map, route.GetBounds()!, labels, project.Margins);
    }

    [Theory]
    [InlineData(960, 720)]
    [InlineData(3840, 2160)]
    public void IntroMatchesReviewedFrames(int width, int height)
    {
        var size = new FrameSize(width, height);
        var snapshot = Capture();
        var pixels = new byte[size.ByteCount];
        var row = new byte[size.Stride];
        int[] indices = [0, 225, 449];
        string Name(int index) => FormattableString.Invariant($"intro-{width}x{height}-{index:D3}.png");
        FontManifest Render(int index)
        {
            var frame = snapshot.EvaluatePreview(index, size);
            return _renderer.Render(frame.Scene, frame.Camera, size, frame.State, pixels);
        }

        // Never update the references or bypass comparison, even when capturing candidates.
        if (Environment.GetEnvironmentVariable("VMS_GOLDEN_CANDIDATES") == "1")
        {
            string folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "Candidates",
                Guid.NewGuid().ToString("N"))).FullName;
            foreach (int index in indices)
            {
                Render(index);
                using var file = new FileStream(Path.Combine(folder, Name(index)), FileMode.CreateNew);
                OutputValidationTests.Save(file, size, pixels);
            }
        }

        foreach (int index in indices)
        {
            string name = Name(index);
            var fonts = Render(index);
            Assert.Equal(2, fonts.Labels.Length);
            foreach (var label in fonts.Labels)
            {
                var face = Assert.Single(label.Resolved);
                Assert.Equal("Segoe UI", face.Family);
                Assert.Equal("Regular", face.Face);
                Assert.False(string.IsNullOrWhiteSpace(face.Version));
            }

            using var stream = typeof(GoldenFrameTests).Assembly.GetManifestResourceStream("Golden." + name);
            Assert.NotNull(stream);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var image = Assert.Single(decoder.Frames);
            Assert.Equal(width, image.PixelWidth);
            Assert.Equal(height, image.PixelHeight);
            Assert.Equal(PixelFormats.Bgra32, image.Format);
            for (int y = 0; y < height; y++)
            {
                image.CopyPixels(new System.Windows.Int32Rect(0, y, width, 1), row, size.Stride, 0);
                CompareRow(name, y, row, pixels.AsSpan(y * size.Stride, size.Stride));
            }
        }
    }

    [Fact]
    public void OneChannelBeyondToleranceFailsEvenAtTheLastPixel()
    {
        byte[] expected = [0, 0, 0, 255, 64, 70, 230, 255];
        byte[] actual = (byte[])expected.Clone();
        actual[6] -= Accuracy.RenderChannel;
        CompareRow("probe", 9, expected, actual);
        actual[6]--;
        var failure = Assert.Throws<Xunit.Sdk.FailException>(() => CompareRow("probe", 9, expected, actual));
        Assert.Contains("(1, 9) channel R", failure.Message);
    }

    private static void CompareRow(string name, int y, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            int delta = Math.Abs(expected[i] - actual[i]);
            if (delta > Accuracy.RenderChannel || (i % 4 == 3 && actual[i] != 255))
                Assert.Fail($"{name} at ({i / 4}, {y}) channel {"BGRA"[i % 4]} expected {expected[i]}, " +
                    $"got {actual[i]} (delta {delta}, tolerance {Accuracy.RenderChannel}, opaque scene).");
        }
    }
}
