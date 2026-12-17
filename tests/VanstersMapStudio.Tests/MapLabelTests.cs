using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MapLabelTests
{
    private static readonly ProjectProjection Projection = new(new(18, Hemisphere.North));
    private static readonly Wgs84Point Center = new(-75, 46);
    private static readonly FrameCamera Camera = new(Projection.Project(Center), 1);
    private static readonly MapTheme Theme = ProjectTheme.CreateDefault().Current;
    private static readonly MapLabels Labels = MapLabels.Default("Lake loop", "Northern Ontario") with
    {
        Places = [new("Île Verte", Center)]
    };
    private readonly Direct2DFrameRenderer _renderer = new();

    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.001, 46), new(-74.999, 46)]]
    };

    [Theory]
    [InlineData(960, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void MeasuredLabelsHaveSolidInkAndContrastingHalosInPreviewAndDecodedPng(int width, int height)
    {
        var size = new FrameSize(width, height);
        var layout = MapLabelLayout.Prepare(Labels, Theme, Projection, _renderer);
        var state = new FrameState(0, layout.At(Camera, size));
        var scene = new FrameScene(new(150, 150, 150), []);
        var preview = PreviewBitmap.Render(_renderer, scene, Camera, size, state, out var fonts);
        var displayed = new byte[size.ByteCount];
        preview.CopyPixels(displayed, size.Stride, 0);
        var pixels = new byte[size.ByteCount];
        var manifest = PngPixels.RenderStraightBgra(_renderer, scene, Camera, size, state, pixels);
        Assert.Equal(JsonSerializer.Serialize(fonts), JsonSerializer.Serialize(manifest));
        Assert.True(displayed.AsSpan().SequenceEqual(PngAlphaTests.EncodeAndDecode(size, pixels)));
        Assert.Equal(3, fonts.Labels.Length);
        var transform = new FrameTransform(Camera, size);
        for (int i = 0; i < fonts.Labels.Length; i++)
        {
            var label = Assert.IsType<MapText>(state.Foreground[i]);
            var metrics = fonts.Labels[i];
            Assert.False(metrics.MayClip);
            Assert.False(metrics.Substituted);
            Assert.Equal(i == 0 ? 48 : 32, metrics.Requested.SizePixels);
            var origin = transform.WorldToScreen(label.TopLeft);
            int ink = 0, outline = 0;
            for (int y = (int)origin.Y; y < origin.Y + metrics.HeightPixels; y++)
                for (int x = (int)origin.X; x < origin.X + metrics.WidthPixels; x++)
                {
                    byte red = displayed[y * size.Stride + x * 4 + 2];
                    if (red == Theme.Text.R) ink++;
                    if (red == 0) outline++;
                }
            Assert.True(ink > 100, $"Missing foreground in {layout.Role(i)}");
            Assert.True(outline > 100, $"Missing halo in {layout.Role(i)}");
        }
    }

    [Fact]
    public void HeadingPositionsStayFixedAndPlaceCentersTrackProjectionThroughPanAndZoom()
    {
        var theme = Theme with { LabelFont = new("Missing VMS 6F654", 22) { Fallbacks = ["Arial"] } };
        var layout = MapLabelLayout.Prepare(Labels, theme, Projection, _renderer);
        var size = new FrameSize(960, 720);
        var transform = new FrameTransform(Camera, size);
        var moved = transform.Pan(75, -35) with { MetresPerPixel = 0.5 };
        var metrics = _renderer.Measure(Labels.Places[0].Text, new("Arial", 22));
        foreach (var camera in new[] { Camera, moved })
        {
            var map = new FrameTransform(camera, size);
            var items = layout.At(camera, size).Cast<MapText>().ToArray();
            Assert.Equal(new PixelPoint(102, 78), map.WorldToScreen(items[0].TopLeft));
            Assert.True(map.WorldToScreen(items[1].TopLeft).Y >= 78 + _renderer.Measure(Labels.Title, Theme.TitleFont).HeightPixels);
            var anchor = map.WorldToScreen(Projection.Project(Center));
            var corner = map.WorldToScreen(items[2].TopLeft);
            Assert.Equal(anchor.X, corner.X + metrics.WidthPixels / 2, 5);
            Assert.Equal(anchor.Y, corner.Y + metrics.HeightPixels / 2, 5);
        }
        var hidden = MapLabelLayout.Prepare(Labels with { ShowTitle = false }, theme, Projection, _renderer);
        Assert.Equal("Region", hidden.Role(0));
        Assert.Equal(new PixelPoint(102, 78), transform.WorldToScreen(((MapText)hidden.At(Camera, size)[0]).TopLeft));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => layout.At(Camera, size, cancelled));
        Assert.Throws<OperationCanceledException>(() => MapLabelLayout.Prepare(Labels, theme, Projection, _renderer, cancelled));
    }

    [Fact]
    public void InkAndHaloAtEveryFrameEdgeProduceDiagnostics()
    {
        var size = new FrameSize(220, 90);
        var transform = new FrameTransform(Camera, size);
        var pixels = new byte[size.ByteCount];
        var scene = new FrameScene(new(95, 95, 95), []);
        TextMeasurement Draw(int x, int y, int halo)
        {
            var item = new MapText(transform.ScreenToWorld(new(x, y)), "Hill", Theme.LabelFont, Theme.Text)
                { HaloPixels = halo };
            return Assert.Single(_renderer.Render(scene, Camera, size, new(0, [item]), pixels).Labels);
        }
        Assert.False(Draw(20, 10, 0).MayClip);
        Assert.DoesNotContain((byte)0, pixels);
        Assert.True(Draw(-15, 10, 2).MayClip);
        Assert.True(Draw(20, -18, 2).MayClip);
        Assert.True(Draw(205, 10, 2).MayClip);
        Assert.True(Draw(20, 70, 2).MayClip);
        Assert.Contains(Enumerable.Range(-8, 16), x => !Draw(x, 10, 0).MayClip && Draw(x, 10, 4).MayClip);
        Assert.Throws<ArgumentOutOfRangeException>(() => Draw(20, 10, MapLabels.MaxHalo + 1));
    }

    [Fact]
    public async Task EditsPreserveCameraAndMetadataAndRoundTripWithoutDirtyingReadOnlyProject()
    {
        var folder = Directory.CreateTempSubdirectory("MapLabels");
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            var path = Path.Combine(folder.FullName, "Trip.vmsproj");
            await new ProjectStorage().SaveAsync(Trip(), path, new ResourceLimits(new AppSettings()));
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await shell.OpenProjectAsync(path, () => false));
            using var view = shell.CreateViewport();
            await view.ResizeAsync(new(640, 360));
            await view.LoadAsync();
            await view.PanAsync(20, 10);
            var camera = view.Camera;
            var editor = view.CreateLabelEditor();
            editor.Title = "New heading";
            editor.ShowRegion = false;
            editor.Places.Add(new() { Text = "Lake", Longitude = "-75,0001", Latitude = "46" });
            Assert.True(await view.ApplyLabelsAsync(editor), editor.Error);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal("Lake", shell.Project!.Title);
            Assert.True(await shell.SaveProjectAsync(path));
            editor.LabelFamily = "Arial";
            editor.LabelSize = "25,5";
            editor.Halo = "3";
            Assert.True(await view.ApplyLabelsAsync(editor), editor.Error);
            Assert.Equal(camera, view.Camera);
            Assert.True(await shell.SaveProjectAsync(path));
            Assert.Contains("-75.0001", await File.ReadAllTextAsync(path));
            Assert.True(await shell.OpenProjectAsync(path, () => false));
            var project = shell.Project!;
            Assert.Equal("New heading", project.Labels.Title);
            Assert.False(project.Labels.ShowRegion);
            Assert.Equal(3, project.Labels.HaloPixels);
            Assert.Equal(new Wgs84Point(-75.0001, 46), Assert.Single(project.Labels.Places).Location);
            Assert.Equal(new ThemeFont("Arial", 25.5f), project.Theme.Current.LabelFont);
            Assert.False(shell.HasUnsavedProject);

            using var other = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await other.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            using var locked = other.CreateViewport();
            await locked.ResizeAsync(new(640, 360));
            await locked.LoadAsync();
            Assert.NotNull(locked.Image);
            var edits = locked.CreateLabelEditor();
            edits.Title = "Blocked";
            Assert.False(await locked.ApplyLabelsAsync(edits));
            Assert.Equal(project.Labels, other.Project!.Labels);
            Assert.False(other.HasUnsavedProject);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task InvalidDraftsAndCancellationPreserveExistingFrameThemeAndLabels()
    {
        var project = Trip();
        using var view = new MapViewportViewModel(project, _renderer);
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        var initial = view.Image;
        var labels = project.Labels;
        var style = project.Theme.Current;
        foreach (Action<MapLabelsViewModel> change in new Action<MapLabelsViewModel>[]
        {
            d => d.Title = " ", d => d.Halo = "-1", d => d.Halo = "5", d => d.LabelSize = "NaN",
            d => d.TitleSize = "1", d => d.LabelFamily = @"C:\Fonts\private",
            d => d.Places.Add(new() { Text = "Elsewhere", Longitude = "-81", Latitude = "46" }),
            d => d.Places.Add(new() { Text = "Bad", Longitude = "-75", Latitude = "NaN" }),
            d => d.Places.Add(new() { Text = "Bad", Longitude = "-75", Latitude = "x" })
        })
        {
            var draft = view.CreateLabelEditor();
            draft.TitleFamily = "Arial";
            change(draft);
            Assert.False(await view.ApplyLabelsAsync(draft));
            Assert.NotNull(draft.Error);
            Assert.True(view.CanEditStroke);
        }
        var cancelled = view.CreateLabelEditor();
        cancelled.Title = "Cancelled";
        cancelled.TitleMargin = "20";
        Assert.False(await view.ApplyLabelsAsync(cancelled, new CancellationToken(true)));
        Assert.Equal(SafeMargins.Default, project.Margins);
        Assert.Same(initial, view.Image);
        Assert.Same(labels, project.Labels);
        Assert.Same(style, project.Theme.Current);
    }

    [Fact]
    public async Task FailedCandidateRenderPreservesLabelsAndAllowsRetry()
    {
        var renderer = new FailingRenderer();
        var project = Trip();
        using var view = new MapViewportViewModel(project, renderer);
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        var before = view.Image;
        var draft = view.CreateLabelEditor();
        draft.Title = "Edited";
        draft.LabelFamily = "Arial";
        draft.TitleMargin = "15";
        renderer.Fail = true;
        Assert.False(await view.ApplyLabelsAsync(draft));
        Assert.NotNull(draft.Error);
        Assert.Same(before, view.Image);
        Assert.Equal("Lake", project.Labels.Title);
        Assert.Equal(Theme, project.Theme.Current);
        Assert.Equal(SafeMargins.Default, project.Margins);
        renderer.Fail = false;
        Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
        Assert.NotSame(before, view.Image);
        Assert.Equal("Edited", project.Labels.Title);
        Assert.Equal(15, project.Margins.TitlePercent);
    }

    private sealed class FailingRenderer : IFrameRenderer
    {
        private readonly Direct2DFrameRenderer _inner = new();
        public bool Fail { get; set; }
        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            _inner.Measure(text, font, token);
        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            Span<byte> destination, CancellationToken cancellationToken = default) =>
            Fail ? throw new InvalidOperationException() : _inner.Render(scene, camera, size, state, destination, cancellationToken);
    }

    [Fact]
    public async Task InvalidSavedCoordinatesAreRejectedBeforeReplacingAnOpenProject()
    {
        var folder = Directory.CreateTempSubdirectory("MapLabels");
        try
        {
            string path = Path.Combine(folder.FullName, "test.vmsproj");
            var trip = Trip();
            trip.SetLabels(Labels);
            await new ProjectStorage().SaveAsync(trip, path, new ResourceLimits(new AppSettings()));
            var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
            json["Labels"]!["Places"]![0]!["Location"]!["Longitude"] = -81;
            await File.WriteAllTextAsync(path, json.ToJsonString());
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(new() { Name = "Stay", Title = "Lake", Region = "Ontario" }, () => true));
            Assert.False(await shell.OpenProjectAsync(path, () => true));
            Assert.Equal("Stay", shell.Project!.Name);
            Assert.True(shell.HasUnsavedProject);
        }
        finally { folder.Delete(true); }
    }
}
