using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class RouteStrokeTests
{
    private static readonly FrameSize Size = new(128, 128);

    private static byte[] Render(RouteStroke stroke, FrameCamera camera)
    {
        var frame = new byte[Size.ByteCount];
        new Direct2DFrameRenderer().Render(new FrameScene(default, [stroke]), camera, Size,
            new FrameState(0, []), frame);
        return frame;
    }

    [Theory]
    [InlineData(StrokeCap.Flat, StrokeJoin.Miter)]
    [InlineData(StrokeCap.Square, StrokeJoin.Bevel)]
    [InlineData(StrokeCap.Round, StrokeJoin.Round)]
    [InlineData(StrokeCap.Flat, StrokeJoin.Round)]
    [InlineData(StrokeCap.Round, StrokeJoin.Bevel)]
    public void NativeStrokeUsesBothCapsAndTheSelectedCorner(StrokeCap cap, StrokeJoin join)
    {
        // The elbow turns north at pixel (64,64), with a 12-pixel half width.
        var stroke = new RouteStroke([new(-32, 0), new(0, 0), new(0, 32)], new Rgba(133, 133, 133), 24, cap, join);
        var frame = Render(stroke, new(default, 1));
        byte Alpha(int x, int y) => frame[y * Size.Stride + x * 4 + 3];
        Assert.Equal(cap == StrokeCap.Flat ? 0 : 255, Alpha(26, 64));
        Assert.Equal(cap == StrokeCap.Flat ? 0 : 255, Alpha(64, 26));
        Assert.Equal(cap == StrokeCap.Square ? 255 : 0, Alpha(22, 74));
        Assert.Equal(cap == StrokeCap.Square ? 255 : 0, Alpha(74, 22));
        Assert.Equal(join == StrokeJoin.Bevel ? 0 : 255, Alpha(71, 71));
        Assert.Equal(join == StrokeJoin.Miter ? 255 : 0, Alpha(74, 74));
    }

    [Theory]
    [InlineData(0.125, 4)]
    [InlineData(1, 8)]
    [InlineData(16, 14)]
    public void CompleteGrayRouteStaysOnTheProjectedLineAtZeroProgress(double scale, int width)
    {
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.01, 0), new(-74.99, 0)]]
        };
        project.Theme.SetOverrides(new() { RouteWidthPixels = width, RouteCap = StrokeCap.Round, RouteJoin = StrokeJoin.Bevel });
        var projection = new ProjectProjection(new ProjectGrid(18, Hemisphere.North));
        var stroke = Assert.Single(new RouteGeometry(project).CreateStrokes(projection, project.Theme.Current));
        var middle = projection.Project(new(-75, 0));
        var frame = Render(stroke, new FrameCamera(new(middle.Easting, middle.Northing + 8 * scale), scale));
        for (int x = 0; x < Size.Width; x++)
        {
            int offset = 72 * Size.Stride + x * 4;
            Assert.True(frame.AsSpan(offset, 4).SequenceEqual(new byte[] { 133, 133, 133, 255 }));
        }
        Assert.Equal(width, Enumerable.Range(0, Size.Height).Count(y => frame[y * Size.Stride + 64 * 4 + 3] == 255));
    }

    [Fact]
    public async Task ApplyingStylePreservesCameraAndOtherEditsAndSurvivesReopening()
    {
        var folder = Directory.CreateTempSubdirectory("Route stroke ");
        try
        {
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
            {
                RouteSegments = [[new(-75.001, 0), new(-74.999, 0)]]
            };
            project.Theme.SetOverrides(new() { StarSizePixels = 17 });
            await new ProjectStorage().SaveAsync(project, path, new ResourceLimits(new AppSettings()));
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await shell.OpenProjectAsync(path, () => false));
            using var view = shell.CreateViewport();
            await view.ResizeAsync(Size);
            await view.LoadAsync();
            Assert.Equal(StrokeCap.Flat, view.Cap);
            Assert.Equal(StrokeJoin.Miter, view.Join);
            await view.ZoomAsync(new(64, 64), 2);
            var camera = view.Camera;
            var initial = view.Image;
            foreach (string invalid in new[] { "0", "-2", "NaN", "Infinity", "bad" })
            {
                view.WidthText = invalid;
                await view.ApplyStrokeAsync();
                Assert.NotNull(view.StrokeError);
                Assert.False(shell.HasUnsavedProject);
                Assert.Same(initial, view.Image);
            }
            view.Icon = ActivityIcon.Canoe;
            view.MarkerSizeText = "NaN";
            await view.ApplyMarkerAsync();
            Assert.NotNull(view.MarkerError);
            Assert.False(shell.HasUnsavedProject);
            view.MarkerSizeText = "36";
            await view.ApplyMarkerAsync();
            Assert.Null(view.MarkerError);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(camera, view.Camera);
            view.OrientMarker = true;
            await view.ApplyMarkerAsync();
            view.WidthText = "16";
            view.Cap = StrokeCap.Round;
            view.Join = StrokeJoin.Bevel;
            await view.ApplyStrokeAsync();
            Assert.Null(view.StrokeError);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(camera, view.Camera);
            Assert.NotSame(initial, view.Image);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            var style = shell.Project!.Theme.Current;
            Assert.Equal(16, style.RouteWidthPixels);
            Assert.Equal(StrokeCap.Round, style.RouteCap);
            Assert.Equal(StrokeJoin.Bevel, style.RouteJoin);
            Assert.Equal(ActivityIcon.Canoe, style.Icon);
            Assert.Equal(36, style.ActivitySizePixels);
            Assert.True(style.OrientMarker);
            Assert.Equal(17, style.StarSizePixels);

            using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            using var snapshot = reader.CreateViewport();
            await snapshot.ResizeAsync(Size);
            await snapshot.LoadAsync();
            Assert.False(snapshot.CanEditStroke);
            snapshot.Icon = ActivityIcon.Vehicle;
            Assert.True(snapshot.OrientMarker);
            snapshot.OrientMarker = false;
            snapshot.MarkerSizeText = "22";
            await snapshot.ApplyMarkerAsync();
            snapshot.WidthText = "12";
            await snapshot.ApplyStrokeAsync();
            Assert.Equal(style, reader.Project!.Theme.Current);
        }
        finally { folder.Delete(true); }
    }
}
