using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

[Collection("Compiled WPF windows")]
public sealed class SafeAreaTests
{
    private static AdventureProject Trip() => new("Trip", AdventureActivity.Hiking, "Lake", "North")
    {
        RouteSegments = [[new(-75.001, 46), new(-74.999, 46)]]
    };

    [Fact]
    public void SymmetricInsetsUseEachAxisAndAcceptAnExactBoundary()
    {
        var size = new FrameSize(3840, 2160);
        var margins = SafeMargins.Default;
        var title = margins.Title(size);
        Assert.Equal(new PixelBounds(384, 216, 3456, 1944), title);
        Assert.Equal(new PixelBounds(192, 108, 3648, 2052), margins.Action(size));
        Assert.True(margins.Action(size).Contains(title));
        Assert.True(title.Contains(title));
        Assert.False(title.Contains(title with { Left = Math.BitDecrement(title.Left) }));
        Assert.False(title.Contains(title with { Top = title.Top - 1 }));
        Assert.False(title.Contains(title with { Right = title.Right + 1 }));
        Assert.False(title.Contains(title with { Bottom = title.Bottom + 1 }));
        Assert.Equal(new PixelBounds(0, 0, 1, 1), new SafeMargins(0, 0).Title(new(1, 1)));
        Assert.Equal(new PixelBounds(12.625, 25.125, 88.375, 175.875), new SafeMargins(12.5, 12.5).Title(new(101, 201)));
        Assert.Throws<ArgumentOutOfRangeException>(() => margins.Title(new(0, 100)));
    }

    [Theory]
    [InlineData(801, 501, 1.25)]
    [InlineData(3840, 2160, 2)]
    [InlineData(701, 901, 1.5)]
    public void GuidesFollowRoundedAndCappedPreviewDimensions(int width, int height, double dpi)
    {
        var surface = new ViewportSurface(new Size(width, height), new DpiScale(dpi, dpi));
        var guide = surface.ToRect(SafeMargins.Default.Title(surface.Frame));
        Assert.Equal(width * 0.1, guide.Left, 8);
        Assert.Equal(height * 0.1, guide.Top, 8);
        Assert.Equal(width * 0.9, guide.Right, 8);
        Assert.Equal(height * 0.9, guide.Bottom, 8);
    }

    [Fact]
    public async Task WarningFollowsGeographicInkOnPanAndResizeEvenWithGuidesHidden()
    {
        var project = Trip();
        project.SetLabels(project.Labels with { Places = [new("Isle", new(-75, 46))] });
        using var view = new MapViewportViewModel(project, new Direct2DFrameRenderer());
        await view.ResizeAsync(new(1000, 500));
        await view.LoadAsync();
        Assert.False(view.ShowGuides);
        Assert.Null(view.LabelWarning);
        await view.PanAsync(420, 0);
        Assert.Contains("Place 1 extends outside the title-safe area", view.LabelWarning);
        Assert.DoesNotContain("outside the frame", view.LabelWarning);
        var camera = view.Camera;
        var draft = view.CreateLabelEditor();
        draft.TitleMargin = draft.ActionMargin = "0";
        Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
        Assert.Equal(camera, view.Camera);
        Assert.Null(view.LabelWarning);
        draft.TitleMargin = "10";
        Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
        Assert.Contains("title-safe", view.LabelWarning);
        await view.ResizeAsync(new(1500, 500));
        Assert.Null(view.LabelWarning);
        await view.PanAsync(350, 0);
        Assert.Contains("Place 1 may extend outside the frame", view.LabelWarning);
        await view.FitAsync();
        Assert.Null(view.LabelWarning);
    }

    [Fact]
    public async Task HaloAloneCanCrossTitleBoundaryWithoutClippingTheFrame()
    {
        var project = Trip();
        project.SetLabels(project.Labels with
        {
            ShowTitle = false, ShowRegion = false, HaloPixels = 0, Places = [new("Island", new(-75, 46))]
        });
        var renderer = new Direct2DFrameRenderer();
        using var view = new MapViewportViewModel(project, renderer);
        var size = new FrameSize(1000, 500);
        await view.ResizeAsync(size);
        await view.LoadAsync();
        var projection = new RouteGeometry(project).GetBounds()!.Projection;
        var layout = MapLabelLayout.Prepare(project.Labels, project.Theme.Current, projection, renderer);
        var scene = new FrameScene(default, layout.At(view.Camera, size, project.Margins));
        var report = renderer.Render(scene, view.Camera, size, new(0, []), new byte[size.ByteCount]);
        var ink = Assert.Single(report.Labels).InkBounds!.Value;
        await view.PanAsync(project.Margins.Title(size).Right - ink.Right - 1, 0);
        Assert.Null(view.LabelWarning);
        var draft = view.CreateLabelEditor();
        draft.Halo = "4";
        Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
        Assert.Contains("Place 1 extends outside the title-safe area", view.LabelWarning);
        Assert.DoesNotContain("outside the frame", view.LabelWarning);
    }

    [Fact]
    public async Task InvalidMarginsLeaveTextStyleAndFrameUntouched()
    {
        var project = Trip();
        using var view = new MapViewportViewModel(project, new Direct2DFrameRenderer());
        await view.ResizeAsync(new(640, 360));
        await view.LoadAsync();
        var image = view.Image;
        var theme = project.Theme.Current;
        foreach (var (title, action) in new[] { ("-1", "0"), ("10", "-1"), ("5", "6"), ("50", "5"),
            ("NaN", "5"), ("10", "NaN"), ("1e500", "0"), ("", "2"), ("10", "invalid") })
        {
            var draft = view.CreateLabelEditor();
            draft.TitleMargin = title;
            draft.ActionMargin = action;
            draft.Title = "Rejected";
            draft.TitleSize = "36";
            Assert.False(await view.ApplyLabelsAsync(draft));
            Assert.NotNull(draft.Error);
            Assert.Equal(SafeMargins.Default, project.Margins);
            Assert.Equal("Lake", project.Labels.Title);
            Assert.Same(theme, project.Theme.Current);
            Assert.Same(image, view.Image);
        }
    }

    [Fact]
    public async Task OnlyAppliedMarginsPersistAndReadOnlyViewCanToggleGuides()
    {
        var folder = Directory.CreateTempSubdirectory("SafeArea");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            await new ProjectStorage().SaveAsync(Trip(), path, new ResourceLimits(new AppSettings()));
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            using var view = shell.CreateViewport();
            await view.ResizeAsync(new(800, 500));
            await view.LoadAsync();
            view.ShowGuides = true;
            Assert.False(shell.HasUnsavedProject);
            var draft = view.CreateLabelEditor();
            draft.TitleMargin = "12,5";
            draft.ActionMargin = "6,25";
            Assert.True(await view.ApplyLabelsAsync(draft), draft.Error);
            Assert.True(shell.HasUnsavedProject);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            string json = await File.ReadAllTextAsync(path);
            Assert.Contains("6.25", json);
            Assert.DoesNotContain("ShowGuides", json);
            Assert.True(await shell.OpenProjectAsync(path, () => false));
            Assert.Equal(new SafeMargins(12.5, 6.25), shell.Project!.Margins);
            Assert.False(shell.HasUnsavedProject);
            using var other = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await other.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            using var reader = other.CreateViewport();
            await reader.ResizeAsync(new(800, 500));
            await reader.LoadAsync();
            Assert.False(reader.ShowGuides);
            reader.ShowGuides = true;
            var edit = reader.CreateLabelEditor();
            Assert.Equal("12,5", edit.TitleMargin);
            edit.TitleMargin = "20";
            Assert.False(await reader.ApplyLabelsAsync(edit));
            Assert.Equal(view.Margins, reader.Margins);
            Assert.False(other.HasUnsavedProject);

            var doc = JsonNode.Parse(json)!;
            doc["Margins"]!["ActionPercent"] = 30;
            var invalid = Path.Combine(folder.FullName, "Invalid.vmsproj");
            await File.WriteAllTextAsync(invalid, doc.ToJsonString());
            var active = shell.Project;
            Assert.False(await shell.OpenProjectAsync(invalid, () => true));
            Assert.Same(active, shell.Project);
            doc.AsObject().Remove("Margins");
            await File.WriteAllTextAsync(invalid, doc.ToJsonString());
            Assert.True(await shell.OpenProjectAsync(invalid, () => false));
            Assert.Equal(SafeMargins.Default, shell.Project!.Margins);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            folder.Delete(true);
        }
    }

    [Fact]
    public void CompiledGuidesAreVisibleOverTheImageAndAbsentFromDecodedPng()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var trip = Trip();
                    var renderer = new Direct2DFrameRenderer();
                    using var model = new MapViewportViewModel(trip, renderer);
                    var window = new MapViewportWindow(model);
                    try
                    {
                        var size = new FrameSize(800, 500);
                        await model.ResizeAsync(size);
                        await model.LoadAsync();
                        var dialog = new MapLabelsWindow(model);
                        try
                        {
                            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                            Assert.IsType<TextBox>(dialog.FindName("TitleMarginInput")).Text = "15";
                            Assert.IsType<TextBox>(dialog.FindName("ActionMarginInput")).Text = "8";
                            var editor = Assert.IsType<MapLabelsViewModel>(dialog.DataContext);
                            Assert.True(await model.ApplyLabelsAsync(editor), editor.Error);
                        }
                        finally { dialog.Close(); }

                        var guide = Assert.IsType<SafeAreaGuides>(window.FindName("GuideOverlay"));
                        var check = Assert.IsType<CheckBox>(window.FindName("GuideToggle"));
                        var surface = Assert.IsType<RouteSurface>(window.FindName("Surface"));
                        var layoutSize = new Size(size.Width, size.Height);
                        surface.Measure(layoutSize);
                        surface.Arrange(new Rect(layoutSize));
                        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                        Assert.Equal(Visibility.Collapsed, guide.Visibility);
                        var original = model.Image!;
                        check.IsChecked = true;
                        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                        surface.Measure(layoutSize);
                        surface.Arrange(new Rect(layoutSize));
                        surface.UpdateLayout();
                        Assert.True(model.ShowGuides);
                        Assert.Equal(Visibility.Visible, guide.Visibility);
                        Assert.False(guide.IsHitTestVisible);
                        Assert.Equal(new SafeMargins(15, 8), guide.Margins);
                        Assert.Same(original, model.Image);

                        var displayed = new RenderTargetBitmap(size.Width, size.Height, 96, 96, PixelFormats.Pbgra32);
                        displayed.Render(surface);
                        var guided = new byte[size.ByteCount];
                        displayed.CopyPixels(guided, size.Stride, 0);
                        var clean = new byte[size.ByteCount];
                        original.CopyPixels(clean, size.Stride, 0);
                        // Sample the top edges away from labels and the route.
                        foreach (int y in new[] { 40, 75 })
                        {
                            int offset = y * size.Stride + 400 * FrameSize.BytesPerPixel;
                            Assert.False(guided.AsSpan(offset, 240).SequenceEqual(clean.AsSpan(offset, 240)));
                        }

                        var route = new RouteGeometry(trip);
                        var projection = route.GetBounds()!.Projection;
                        var theme = trip.Theme.Current;
                        var progress = route.PrepareProgress(projection, theme);
                        var labels = MapLabelLayout.Prepare(trip.Labels, theme, projection, renderer);
                        var state = new FrameState(0, progress.WithActivityMarker(0, theme)
                            .AddRange(labels.At(model.Camera, size, trip.Margins)));
                        var png = new byte[size.ByteCount];
                        PngPixels.RenderStraightBgra(renderer, new(theme.Background, progress.BaseStrokes),
                            model.Camera, size, state, png);
                        Assert.True(clean.AsSpan().SequenceEqual(PngAlphaTests.EncodeAndDecode(size, png)));
                        check.IsChecked = false;
                        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                        Assert.Equal(Visibility.Collapsed, guide.Visibility);
                        Assert.Same(original, model.Image);
                    }
                    finally { window.Close(); }
                }
                catch (Exception error) { failure = error; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }
}
