using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class LayerControlTests
{
    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.001, 0), new(-74.999, 0)]]
    };

    internal static async Task CheckPanelAsync(MapViewportWindow window, MapViewportViewModel view, AdventureProject trip)
    {
        var toggle = Assert.IsType<ToggleButton>(window.FindName("LayerToggle"));
        var panel = Assert.IsType<ScrollViewer>(window.FindName("LayerPanel"));
        Assert.Equal(Visibility.Collapsed, panel.Visibility);
        toggle.IsChecked = true;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        Assert.Equal(Visibility.Visible, panel.Visibility);
        var size = new Size(216, 380);
        panel.Measure(size);
        panel.Arrange(new Rect(size));
        panel.UpdateLayout();
        var list = Assert.IsType<ItemsControl>(window.FindName("LayerList"));
        Assert.Equal(4, list.Items.Count);
        var row = list.ItemContainerGenerator.ContainerFromIndex(0);
        var check = Assert.IsType<CheckBox>(Find<CheckBox>(row));
        var slider = Assert.IsType<Slider>(Find<Slider>(row));
        var color = Assert.IsType<TextBox>(Find<TextBox>(row));
        Assert.Equal("Labels", check.Content);
        var original = view.Image;
        slider.Value = 60;
        check.IsChecked = false;
        color.Text = "#F0F000";
        await view.FitAsync();
        Assert.NotSame(original, view.Image);
        Assert.Equal(new LayerDisplay(false, 60), trip.Layers.Labels);
        Assert.Equal(new Rgba(240, 240, 0), trip.Theme.Current.Text);
        slider.Value = 100;
        check.IsChecked = true;
        color.Text = "#F5F5F5";
        toggle.IsChecked = false;
        await view.FitAsync();
        Assert.Equal(LayerSettings.Default, trip.Layers);
        Assert.Null(trip.Theme.Overrides.Text);

        static T? Find<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) return match;
                if (Find<T>(child) is { } nested) return nested;
            }
            return null;
        }
    }

    [Fact]
    public void VisibilityFiltersBothInputsAndProtectsAttribution()
    {
        var hidden = new LayerDisplay(false, 75);
        var transparent = new LayerDisplay(true, 0);
        Assert.True(transparent.Visible);
        var settings = new LayerSettings
        {
            Background = hidden, Terrain = hidden, Water = transparent, Roads = hidden,
            RecordedRoute = hidden, Markers = transparent, Labels = hidden
        };
        Assert.False(settings.ReferenceRoute.Visible);
        Assert.Equal(LayerDisplay.Full, settings[MapLayer.Attribution]);
        var items = Enum.GetValues<MapLayer>().Select(layer =>
            (DrawItem)new RouteStroke([new(-1, 0), new(1, 0)], default, 1) { Layer = layer });
        var scene = new FrameScene(default, [.. items]) { Display = settings };
        var state = new FrameState(0, scene.Layers);
        Assert.Equal([MapLayer.Attribution, MapLayer.Attribution], scene.InDrawOrder(state).Select(i => i.Layer));
        var reference = scene with { Display = settings with { ReferenceRoute = LayerDisplay.Full } };
        Assert.Equal([MapLayer.ReferenceRoute, MapLayer.ReferenceRoute, MapLayer.Attribution, MapLayer.Attribution],
            reference.InDrawOrder(state).Select(i => i.Layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LayerDisplay(true, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LayerDisplay(false, -1));
    }

    [Fact]
    public void FadeCompositesEachLayerOnceAndPreservesAlphaThroughPng()
    {
        var size = new FrameSize(100, 100);
        var camera = new FrameCamera(default, 1);
        var renderer = new Direct2DFrameRenderer();
        var line = new RouteStroke([new(-40, 0), new(40, 0)], new(0, 0, 255), 10);
        var state = new FrameState(0, [line with { Color = new(255, 0, 0) }]);
        var scene = new FrameScene(new(255, 255, 255), [line])
        {
            Display = new() { Background = new(false, 100), RecordedRoute = new(true, 50) }
        };
        var preview = PreviewBitmap.Render(renderer, scene, camera, size, state);
        var shown = new byte[size.ByteCount];
        preview.CopyPixels(shown, size.Stride, 0);
        int center = 50 * size.Stride + 50 * FrameSize.BytesPerPixel;
        Assert.Equal(0, shown[3]);
        Assert.InRange(shown[center + 3], 127, 128);
        Assert.Equal(shown[center + 3], shown[center + 2]);
        Assert.Equal(0, shown[center]);
        var output = new byte[size.ByteCount];
        PngPixels.RenderStraightBgra(renderer, scene, camera, size, state, output);
        var decoded = PngAlphaTests.EncodeAndDecode(size, output);
        Assert.Equal(255, decoded[center + 2]);
        Assert.Equal(shown[center + 3], decoded[center + 3]);
        Assert.Equal(0, decoded[3]);

        var layered = scene with
        {
            Display = scene.Display with { Background = new(true, 50), Terrain = new(true, 50) },
            Background = new(0, 255, 0, 128),
            Layers = [line, line with { Layer = MapLayer.Background },
                new MapRaster(new(-10, 10), new(10, -10), new(1, 1), [0, 0, 0, 255])]
        };
        renderer.Render(layered, camera, size, state, shown);
        Assert.InRange(shown[3], 63, 65);
        Assert.InRange(shown[center + 3], 221, 225);
        Assert.InRange(shown[center], 30, 34);
        Assert.InRange(shown[center + 2], 127, 128);
    }

    [Fact]
    public void FadedMarkersAndTextKeepTheirInternalContrastAndHiddenTextLeavesNoFontEntry()
    {
        var size = new FrameSize(200, 100);
        var camera = new FrameCamera(default, 1);
        var renderer = new Direct2DFrameRenderer();
        var marker = new ActivityMarker(new(-50, 0), ActivityIcon.Hiking, 48, new(255, 200, 0));
        var text = new MapText(new(0, 20), "Hill", "Segoe UI", 24, new(255, 255, 255)) { HaloPixels = 3 };
        var state = new FrameState(0, [marker, text]);
        var scene = new FrameScene(default, [])
        {
            Display = new() { Markers = new(true, 50), Labels = new(true, 25) }
        };
        var pixels = new byte[size.ByteCount];
        var fonts = renderer.Render(scene, camera, size, state, pixels);
        Assert.Single(fonts.Labels);
        int MaxAlpha(int fromX, int toX)
        {
            int max = 0;
            for (int y = 0; y < size.Height; y++)
            for (int x = fromX; x < toX; x++)
                max = Math.Max(max, pixels[y * size.Stride + x * FrameSize.BytesPerPixel + 3]);
            return max;
        }
        Assert.InRange(MaxAlpha(0, 90), 127, 128);
        Assert.InRange(MaxAlpha(90, 200), 63, 65);
        var custom = marker with { Image = new IconImage(new(1, 1), [0, 128, 0, 128]) };
        var hidden = scene with { Display = scene.Display with { Labels = new(false, 25) } };
        var second = renderer.Render(hidden, camera, size, new(1, [custom, text]), pixels);
        Assert.Empty(second.Labels);
        Assert.InRange(MaxAlpha(0, 90), 63, 65);
        Assert.Equal(0, MaxAlpha(90, 200));
    }

    [Fact]
    public async Task LiveEditsPreserveCameraOriginalAlphaAndLastValidColors()
    {
        var trip = Trip();
        trip.Theme.SetOverrides(new() { Background = new(20, 30, 40, 128) });
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        var size = new FrameSize(640, 360);
        await view.ResizeAsync(size);
        await view.LoadAsync();
        await view.ZoomAsync(new(320, 180), 2);
        var camera = view.Camera;
        var rows = view.LayerRows;
        var background = rows.Single(r => r.Name == "Background");
        var fill = Assert.Single(background.Colors);
        fill.Text = "not rgb";
        Assert.NotNull(fill.Error);
        Assert.Equal(new Rgba(20, 30, 40, 128), trip.Theme.Current.Background);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(view.Image)) changed.TrySetResult();
        };
        fill.Text = "00ff00";
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(fill.Error);
        Assert.Equal("#00FF00", fill.Swatch);
        Assert.Equal(new Rgba(0, 255, 0, 128), trip.Theme.Current.Background);
        var pixels = new byte[size.ByteCount];
        view.Image!.CopyPixels(pixels, size.Stride, 0);
        Assert.Equal(new byte[] { 0, 128, 0, 128 }, pixels[..4]);

        var route = rows.Single(r => r.Name == "Recorded route");
        route.Colors[0].Text = "#0000FF";
        route.Colors[1].Text = "#FF0000";
        rows.Single(r => r.Name == "Markers").Visible = false;
        rows.Single(r => r.Name == "Labels").Visible = false;
        background.Visible = false;
        view.ProgressPercent = 50;
        for (int i = 1; i <= 50; i++) route.Opacity = i;
        await view.PanAsync(0, 0);
        Assert.Equal(camera, view.Camera);
        Assert.Null(view.LabelWarning);
        view.Image!.CopyPixels(pixels, size.Stride, 0);
        int left = 180 * size.Stride + 160 * FrameSize.BytesPerPixel;
        int right = 180 * size.Stride + 480 * FrameSize.BytesPerPixel;
        Assert.InRange(pixels[left + 2], 127, 128);
        Assert.InRange(pixels[right], 127, 128);
        Assert.Equal(0, pixels[3]);
        route.Visible = false;
        await view.PanAsync(0, 0);
        view.Image!.CopyPixels(pixels, size.Stride, 0);
        Assert.True(pixels.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        route.Colors[0].Text = "#858585";
        Assert.Null(trip.Theme.Overrides.Route);
    }

    [Fact]
    public async Task SaveReopenRejectMalformedAndLoadOlderProjectsWithoutLayerSettings()
    {
        var folder = Directory.CreateTempSubdirectory("Layers");
        try
        {
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            await new ProjectStorage().SaveAsync(Trip(), path, new ResourceLimits(new AppSettings()));
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await shell.OpenProjectAsync(path, () => false));
            using var view = shell.CreateViewport();
            await view.ResizeAsync(new(640, 360));
            await view.LoadAsync();
            var labels = view.LayerRows.Single(r => r.Name == "Labels");
            labels.Opacity = 100;
            Assert.False(shell.HasUnsavedProject);
            labels.Opacity = 37;
            Assert.True(shell.HasUnsavedProject);
            labels.Visible = false;
            labels.Colors[0].Text = "#11AABB";
            view.ProgressWidthText = "0";
            await view.ApplyStrokeAsync();
            Assert.NotNull(view.StrokeError);
            view.ProgressWidthText = "12";
            await view.ApplyStrokeAsync();
            Assert.Null(view.StrokeError);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.False(shell.HasUnsavedProject);
            var active = shell.Project!;
            Assert.Equal(new LayerDisplay(false, 37), active.Layers.Labels);
            Assert.Equal(12, active.Theme.Current.ProgressWidthPixels);
            Assert.Equal(new Rgba(17, 170, 187), active.Theme.Current.Text);
            using var readOnly = new MapViewportViewModel(active, new Direct2DFrameRenderer(), readOnly: true);
            await readOnly.ResizeAsync(new(640, 360));
            await readOnly.LoadAsync();
            var row = readOnly.LayerRows.Single(r => r.Name == "Labels");
            row.Visible = true;
            row.Opacity = 0;
            row.Colors[0].Text = "FF0000";
            Assert.False(row.Visible);
            Assert.Equal(37, row.Opacity);
            Assert.Equal("#11AABB", row.Colors[0].Text);
            Assert.False(shell.HasUnsavedProject);

            var doc = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
            string other = Path.Combine(folder.FullName, "Other.vmsproj");
            doc["Layers"]!["Labels"]!["OpacityPercent"] = 101;
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.False(await shell.OpenProjectAsync(other, () => true));
            Assert.Same(active, shell.Project);
            doc.AsObject().Remove("Layers");
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.True(await shell.OpenProjectAsync(other, () => false));
            Assert.Equal(LayerSettings.Default, shell.Project!.Layers);
        }
        finally { folder.Delete(true); }
    }
}
