using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Export;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.Tests.Fixtures;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class LandmarkTests
{
    private static readonly FrameSize Size = new(800, 500);
    private static readonly Wgs84Point Crossing = new(-75, 46);
    private static AdventureProject Loop() => new("Loop", AdventureActivity.Hiking, "Trip", "North")
    {
        RouteSegments = [[new(-75.004, 46), Crossing, Crossing, new(-74.996, 46),
            new(-75, 46.003), Crossing, new(-75, 45.997)]]
    };

    private static LandmarkRoute Search(AdventureProject project, out ProjectProjection projection)
    {
        var route = new RouteGeometry(project);
        projection = route.GetBounds()!.Projection;
        return RouteOnlyMap.Prepare(route, projection, project.Theme.Current, project.Layers).LandmarkRoute(project);
    }

    [Fact]
    public void SharedVerticesAndStationarySamplesCountOncePerPass()
    {
        var trip = Loop();
        var search = Search(trip, out var projection);
        var point = projection.Project(Crossing);
        var visits = search.Near(point, 10);
        Assert.Equal(2, visits.Length);
        Assert.Equal([0, 4], visits.Select(v => v.Occurrence.StartIndex));
        foreach (var visit in visits)
        {
            Assert.Equal(1, visit.Occurrence.Fraction);
            Assert.Equal(Crossing, visit.Occurrence.Location);
            Assert.Null(visit.TimeUtc);
            Assert.Equal(visit, Assert.Single(search.AtDistance(visit.Occurrence.DistanceMetres)));
        }
        Assert.Throws<OperationCanceledException>(() => search.Near(point, 10, new(true)));
        Assert.Throws<ArgumentException>(() => search.AtDistance(double.NaN));
        Assert.Throws<ArgumentException>(() => search.AtDistance(-1));
        Assert.Throws<ArgumentException>(() => search.AtDistance(1e6));
    }

    [Fact]
    public void InteriorPassesKeepTheirOwnFractionsAndRejectOtherRoutes()
    {
        var trip = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75, 45.999), new(-75, 46.003), new(-75, 45.999)]]
        };
        var search = Search(trip, out var projection);
        var point = projection.Project(Crossing);
        var candidates = search.Near(point, 1);
        Assert.Equal(2, candidates.Length);
        Assert.Equal(0.25, candidates[0].Occurrence.Fraction, 4);
        Assert.Equal(0.75, candidates[1].Occurrence.Fraction, 4);
        var later = candidates[1].Occurrence;
        Assert.Equal(point.Northing, projection.Project(later.Location).Northing, 5);
        Assert.Equal(later.Fraction, Assert.Single(search.AtDistance(later.DistanceMetres)).Occurrence.Fraction, 10);
        Assert.Throws<InvalidDataException>(() => Loop().AddLandmark("Wrong route", later, search));
        var item = new Landmark(Guid.NewGuid(), "Visit", later);
        Assert.Throws<InvalidDataException>(() => trip.RestoreLandmarks([item, item], default));
        Assert.Empty(trip.Landmarks);
    }

    [Fact]
    public void GapHasTwoDistinctEndpointsAndNoSelectableInterior()
    {
        var trip = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.01, 46), new(-75.005, 46)], [], [Crossing],
                [new(-74.995, 46), new(-74.995, 46), new(-74.99, 46)]]
        };
        var search = Search(trip, out var projection);
        Assert.Empty(search.Near(projection.Project(Crossing), 10));
        var metres = RouteDistances.Measure(trip.RouteSegments).CumulativeMetres[0][1];
        var visits = search.AtDistance(metres);
        Assert.Equal(2, visits.Length);
        Assert.Equal(trip.RouteSegments[0][1], visits[0].Occurrence.Location);
        Assert.Equal(trip.RouteSegments[3][1], visits[1].Occurrence.Location);
        Assert.Equal(3, visits[1].Occurrence.SegmentIndex);
        Assert.Equal(1, visits[1].Occurrence.StartIndex);
        Assert.Equal(0, visits[1].Occurrence.Fraction);
        Assert.Throws<InvalidDataException>(() => trip.AddLandmark("Gap",
            visits[0].Occurrence with { StartIndex = 1 }, search));
        Assert.Throws<InvalidDataException>(() => trip.AddLandmark("Stop",
            visits[1].Occurrence with { StartIndex = 0 }, search));
    }

    [Fact]
    public async Task ImportedRecordingInterpolatesUtcAndRejectsCorruptSavedOccurrences()
    {
        var folder = Directory.CreateTempSubdirectory("Landmark ");
        try
        {
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            string file = Path.Combine(folder.FullName, "Track.gpx");
            File.WriteAllText(file, """
                <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1"><trk><trkseg>
                <trkpt lon="-75.004" lat="46"><time>2026-02-02T10:00:00Z</time></trkpt>
                <trkpt lon="-74.996" lat="46"><time>2026-02-02T10:02:00Z</time></trkpt>
                </trkseg></trk></gpx>
                """);
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "Ontario" }, () => true));
            Assert.True(await shell.SaveProjectAsync(path));
            Assert.True(await shell.ImportRecordingAsync(file));
            Assert.True(await shell.SaveProjectAsync(path));
            using var view = shell.CreateViewport();
            await view.ResizeAsync(Size);
            await view.LoadAsync();
            view.DistanceInput = (shell.Project!.Recording!.Distances.TotalMetres / 2).ToString("R", CultureInfo.CurrentCulture);
            await view.FindDistanceAsync();
            var visit = Assert.Single(view.Visits).Candidate;
            Assert.Equal(0.5, visit.Occurrence.Fraction);
            Assert.Equal(new DateTimeOffset(2026, 2, 2, 10, 1, 0, TimeSpan.Zero), visit.TimeUtc);
            Assert.Equal(shell.Project.RecordingAssetId, visit.Occurrence.RouteId);
            view.LandmarkName = "Halfway";
            view.CreateLandmark();
            Assert.True(shell.HasUnsavedProject);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            using var reopened = shell.CreateViewport();
            await reopened.ResizeAsync(Size);
            await reopened.LoadAsync();
            Assert.Equal(visit.Occurrence, reopened.SelectedLandmark!.Occurrence);
            Assert.Equal(50, reopened.ProgressPercent);
            var original = File.ReadAllText(path);
            foreach (string key in new[] { "RouteId", "SegmentIndex", "StartIndex", "Fraction", "Location", "DistanceMetres" })
            {
                var doc = JsonNode.Parse(original)!;
                var occurrence = doc["Landmarks"]![0]!["Occurrence"]!;
                if (key == "Location") occurrence[key]!["Latitude"] = 0;
                else if (key == "RouteId") occurrence[key] = Guid.NewGuid();
                else occurrence[key] = 42;
                File.WriteAllText(path, doc.ToJsonString());
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    new ProjectStorage().OpenAsync(path, new ResourceLimits(new())));
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task DeletionRejectsStaleReviewReadOnlyAndDisposedViews()
    {
        var trip = Loop();
        var lookup = Search(trip, out var projection);
        var visit = lookup.Near(projection.Project(Crossing), 1)[1].Occurrence;
        var item = trip.AddLandmark("Return", visit, lookup);
        using var reader = new MapViewportViewModel(trip, new Direct2DFrameRenderer(), readOnly: true);
        await reader.LoadAsync();
        Assert.False(reader.DeleteLandmark(_ => throw new InvalidOperationException()));
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.LoadAsync();
        var added = new Minimap(Guid.NewGuid(), "New", 800, 600, item.Id, null);
        Assert.False(view.DeleteLandmark(review =>
        {
            Assert.Empty(review.Linked);
            trip.ApplyMinimap(added, null, lookup);
            return true;
        }));
        Assert.Same(item, Assert.Single(trip.Landmarks));
        Assert.Same(added, Assert.Single(trip.Minimaps));
        Assert.Contains("changed", view.LandmarkHint);
        Assert.False(view.DeleteLandmark(_ => { view.Dispose(); return true; }));
        Assert.False(view.DeleteLandmark(_ => throw new InvalidOperationException()));
        Assert.Same(item, Assert.Single(trip.Landmarks));
        Assert.Same(added, Assert.Single(trip.Minimaps));
    }

    [Fact]
    public async Task DeletingAnUnlinkedLandmarkPreservesThePausedFrameAndRefreshesItsPixels()
    {
        var trip = Loop();
        var lookup = Search(trip, out var projection);
        trip.AddLandmark("Return", lookup.Near(projection.Project(Crossing), 1)[1].Occurrence, lookup);
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        await view.ResizeAsync(Size);
        await view.LoadAsync();
        view.ShowIntroCamera = true;
        view.SeekText = view.LastIntroFrame.ToString(CultureInfo.CurrentCulture);
        await view.SeekAsync();
        var before = new byte[Size.ByteCount];
        view.Image!.CopyPixels(before, Size.Stride, 0);
        var maps = trip.Minimaps;
        Assert.True(view.DeleteLandmark(review =>
        {
            Assert.Empty(review.Linked);
            return true;
        }));
        await view.SeekAsync();
        Assert.Equal(view.LastIntroFrame, view.IntroFrame);
        Assert.True(view.ShowIntroCamera);
        Assert.Empty(trip.Landmarks);
        Assert.True(maps == trip.Minimaps);
        Assert.False(view.DeleteLandmark(_ => throw new InvalidOperationException()));
        var after = new byte[Size.ByteCount];
        view.Image!.CopyPixels(after, Size.Stride, 0);
        Assert.False(before.AsSpan().SequenceEqual(after));
    }

    [Fact]
    public void CompiledVisitListSelectsSecondPassAndRestoresHighlight()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await CheckWindowAsync(dispatcher); }
                catch (Exception e) { failure = e; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)));
        Assert.Null(failure);
    }

    private static async Task CheckWindowAsync(Dispatcher dispatcher)
    {
        var trip = Loop();
        using var view = new MapViewportViewModel(trip, new Direct2DFrameRenderer());
        var window = new MapViewportWindow(view);
        var folder = Directory.CreateTempSubdirectory("Landmark view ");
        try
        {
            await view.ResizeAsync(Size);
            await view.LoadAsync();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            Assert.IsType<ToggleButton>(window.FindName("LandmarkToggle")).IsChecked = true;
            var list = Assert.IsType<ListBox>(window.FindName("VisitList"));
            Assert.True(list.Focusable);
            var projection = new RouteGeometry(trip).GetBounds()!.Projection;
            await view.FindAtPixelAsync(new FrameTransform(view.Camera, Size).WorldToScreen(projection.Project(Crossing)));
            Assert.Equal(2, view.Visits.Length);
            // Supply a hidden input source without activating a window or sending system keystrokes.
            using var input = new HwndSource(new HwndSourceParameters("Route search")
                { WindowStyle = 0, Width = 1, Height = 1 });
            bool Press(Control control, Key key)
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, input, Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                control.RaiseEvent(args);
                return args.Handled;
            }
            var longitude = Assert.IsType<TextBox>(window.FindName("Longitude"));
            var latitude = Assert.IsType<TextBox>(window.FindName("Latitude"));
            longitude.Text = "-75";
            latitude.Text = "46";
            Assert.False(Press(longitude, Key.Right));
            Assert.True(Press(latitude, Key.Enter));
            for (int i = 0; i < 250 && list.Items.Count != 2; i++) await Task.Delay(10);
            Assert.Equal(2, list.Items.Count);
            Assert.False(Press(list, Key.Down));
            Assert.Equal(-1, list.SelectedIndex);
            view.LandmarkName = "Return";
            view.CreateLandmark();
            Assert.Empty(trip.Landmarks);
            list.SelectedIndex = 0;
            await view.FitAsync();
            var first = view.ProgressPercent;
            list.SelectedIndex = 1;
            Assert.True(view.ProgressPercent > first);
            view.CreateLandmark();
            await view.FitAsync();
            var saved = Assert.Single(trip.Landmarks);
            Assert.Equal(4, saved.Occurrence.StartIndex);
            Assert.True(Assert.IsType<Button>(window.FindName("EditLandmarkButton")).IsEnabled);
            var draft = view.CreateLandmarkEditor()!;
            var editor = new LandmarkEditorWindow(view, draft);
            try
            {
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                Assert.IsType<TextBox>(editor.FindName("LabelInput")).Text = "Falls";
                Assert.IsType<TextBox>(editor.FindName("DescriptionInput")).Text = "Return visit";
                Assert.IsType<ComboBox>(editor.FindName("IconInput")).SelectedItem = LandmarkIcon.Diamond;
                var color = Assert.IsType<TextBox>(editor.FindName("ColorInput"));
                Assert.False(color.IsEnabled);
                Assert.IsType<CheckBox>(editor.FindName("ThemeCheck")).IsChecked = false;
                Assert.True(color.IsEnabled);
                color.Text = "#12AB34";
                Assert.IsType<TextBox>(editor.FindName("OffsetX")).Text = "-8";
                Assert.IsType<TextBox>(editor.FindName("OffsetY")).Text = "12";
                Assert.IsType<TextBox>(editor.FindName("FadeInput")).Text = "200";
                Assert.IsType<TextBox>(editor.FindName("ScaleInput")).Text = "400";
                Assert.IsType<TextBox>(editor.FindName("HoldInput")).Text = "5000";
                Assert.Same(saved, Assert.Single(trip.Landmarks));
                Assert.True(view.ApplyLandmark(draft), draft.Error);
            }
            finally { editor.Close(); }
            var edited = Assert.Single(trip.Landmarks);
            Assert.Equal(saved.Id, edited.Id);
            Assert.Same(saved.Occurrence, edited.Occurrence);
            Assert.Equal("Falls", edited.Name);
            Assert.Equal(new LandmarkStyle { Icon = LandmarkIcon.Diamond, Color = new Rgba(18, 171, 52),
                Description = "Return visit", OffsetX = -8, OffsetY = 12,
                FadeMilliseconds = 200, ScaleMilliseconds = 400, HoldMilliseconds = 5000 }, edited.Style);
            await view.FitAsync();
            var path = Path.Combine(folder.FullName, "Loop.vmsproj");
            var storage = new ProjectStorage();
            var limits = new ResourceLimits(new());
            await storage.SaveAsync(trip, path, limits);
            var loaded = (await storage.OpenAsync(path, limits)).Project;
            using var reader = new MapViewportViewModel(loaded, new Direct2DFrameRenderer(), readOnly: true);
            await reader.ResizeAsync(Size);
            await reader.LoadAsync();
            Assert.Equal(edited, reader.SelectedLandmark);
            Assert.Null(reader.CreateLandmarkEditor());
            Assert.False(reader.ApplyLandmark(view.CreateLandmarkEditor()!));
            Assert.Equal(view.ProgressPercent, reader.ProgressPercent);
            var before = new byte[Size.ByteCount];
            var after = new byte[Size.ByteCount];
            view.Image!.CopyPixels(before, Size.Stride, 0);
            reader.Image!.CopyPixels(after, Size.Stride, 0);
            Assert.True(before.AsSpan().SequenceEqual(after));
            var geometry = new RouteGeometry(loaded);
            var bounds = geometry.GetBounds()!;
            var theme = loaded.Theme.Current;
            var renderer = new Direct2DFrameRenderer();
            var map = RouteOnlyMap.Prepare(geometry, bounds.Projection, theme, loaded.Layers);
            var layout = MapLabelLayout.Prepare(loaded.Labels, theme, bounds.Projection, renderer);
            var snapshot = new IntroSnapshot(loaded.Output, map, bounds, layout, loaded.Margins,
                landmarks: loaded.Landmarks);
            int reveal = Enumerable.Range(0, snapshot.Schedule.FrameCount).First(index =>
                snapshot.Schedule.DistanceAt(index, map.TotalMetres) >= edited.Occurrence.DistanceMetres);
            reader.ShowIntroCamera = true;
            foreach (int index in new[] { reveal, reveal - 1, reveal + 1, 0 })
            {
                reader.SeekText = index.ToString(CultureInfo.CurrentCulture);
                await reader.SeekAsync();
                var expected = snapshot.EvaluatePreview(index, Size);
                var symbols = expected.State.Foreground.OfType<LandmarkSymbol>();
                if (index >= reveal)
                {
                    Assert.Equal(LandmarkIcon.Diamond, Assert.Single(symbols).Icon);
                    Assert.Contains(expected.State.Foreground.OfType<MapText>(), text => text.Text == "Falls\nReturn visit");
                }
                else Assert.Empty(symbols);
                renderer.Render(expected.Scene, expected.Camera, Size, expected.State, before);
                reader.Image!.CopyPixels(after, Size.Stride, 0);
                Assert.True(Accuracy.ChannelsMatch(before, after, Accuracy.RenderChannel));
            }
            reader.ShowIntroCamera = false;
            await reader.FitAsync();
            Assert.Equal(edited, reader.SelectedLandmark);
            Assert.Equal(view.ProgressPercent, reader.ProgressPercent);
            Assert.True(Assert.IsType<Button>(window.FindName("NewMinimapButton")).IsEnabled);
            using var composition = view.OpenMinimap(true)!;
            var dialog = new MinimapEditorWindow(composition);
            try
            {
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                Assert.IsType<TextBox>(dialog.FindName("NameInput")).Text = "Return map";
                Assert.IsType<TextBox>(dialog.FindName("WidthInput")).Text = "800";
                var local = Assert.IsType<CheckBox>(dialog.FindName("LocalCamera"));
                Assert.IsType<TextBox>(dialog.FindName("OpacityInput")).Text = "72";
                Assert.IsType<TextBox>(dialog.FindName("RadiusInput")).Text = "36";
                Assert.IsType<TextBox>(dialog.FindName("PaddingInput")).Text = "28";
                Assert.IsType<ComboBox>(dialog.FindName("DensityInput")).SelectedItem = MinimapLabels.Name;
                var zoom = Assert.IsType<TextBox>(dialog.FindName("ZoomInput"));
                Assert.False(zoom.IsEnabled);
                local.IsChecked = true;
                Assert.True(zoom.IsEnabled);
                zoom.Text = "6";
                Assert.IsType<TextBox>(dialog.FindName("MarkerXInput")).Text = "35";
                Assert.IsType<TextBox>(dialog.FindName("MarkerYInput")).Text = "65";
                await composition.PreviewAsync();
                Assert.Null(composition.Error);
                var preview = Assert.IsAssignableFrom<BitmapSource>(composition.Preview);
                var pngSize = new FrameSize(preview.PixelWidth, preview.PixelHeight);
                var clean = new byte[pngSize.ByteCount];
                preview.CopyPixels(clean, pngSize.Stride, 0);
                var tabs = Assert.IsType<TabControl>(dialog.FindName("PreviewTabs"));
                tabs.SelectedIndex = 1;
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                var placed = Assert.IsType<Image>(dialog.FindName("PlacedMinimap"));
                var guides = Assert.IsType<SafeAreaGuides>(dialog.FindName("PlacementGuides"));
                Assert.Equal(trip.Margins, guides.Margins);
                Assert.Same(preview, placed.Source);
                var scale = Assert.IsType<TextBox>(dialog.FindName("ScaleInput"));
                scale.Text = "0";
                Assert.Equal(0, placed.Width);
                scale.Text = "100";
                Assert.Contains("PNG 800×", composition.Placement.Summary);
                Assert.Equal(800d * guides.Width / trip.Output.Preset.IntroSize.Width, placed.Width, 6);
                double left = Canvas.GetLeft(placed), top = Canvas.GetTop(placed);
                Assert.IsType<TextBox>(dialog.FindName("LeftInput")).Text = "100";
                Assert.IsType<TextBox>(dialog.FindName("BottomInput")).Text = "100";
                Assert.True(Canvas.GetLeft(placed) > left);
                Assert.True(Canvas.GetTop(placed) < top);
                scale.Text = "50";
                Assert.Same(preview, placed.Source);
                Assert.Same(preview, composition.Preview);
                Assert.Equal(800, preview.PixelWidth);
                var canvas = Assert.IsType<Canvas>(placed.Parent);
                var extent = new System.Windows.Size(canvas.Width, canvas.Height);
                canvas.Measure(extent);
                canvas.Arrange(new System.Windows.Rect(extent));
                canvas.UpdateLayout();
                var target = new RenderTargetBitmap((int)extent.Width, (int)extent.Height, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                target.Render(canvas);
                var pixel = new byte[4];
                void Sample(double x, double y) => target.CopyPixels(
                    new System.Windows.Int32Rect((int)x, (int)y, 1, 1), pixel, 4, 0);
                Sample(0, 0);
                Assert.Equal(255, pixel[3]);
                var background = pixel.ToArray();
                Sample(Canvas.GetLeft(placed) + placed.Width / 2, Canvas.GetTop(placed) + placed.Height / 2);
                Assert.False(background.SequenceEqual(pixel));
                Sample(canvas.Width / 2, canvas.Height * trip.Margins.ActionPercent / 100);
                Assert.False(background.SequenceEqual(pixel));

                var unchanged = new byte[pngSize.ByteCount];
                preview.CopyPixels(unchanged, pngSize.Stride, 0);
                Assert.True(clean.AsSpan().SequenceEqual(unchanged));
                PngPixels.ConvertToStraightBgra(pngSize, unchanged);
                var decoded = PngAlphaTests.EncodeAndDecode(pngSize, unchanged);
                Assert.True(decoded.AsSpan().SequenceEqual(unchanged));
                Assert.Equal(0, decoded[3]);
                Assert.True(composition.Apply());
                Assert.Equal(new MinimapCamera { Local = true, Zoom = 6, XPercent = 35, YPercent = 65 },
                    Assert.Single(trip.Minimaps).Camera);
                Assert.Equal(new MinimapLayout { OpacityPercent = 72, CornerRadius = 36, Padding = 28, Labels = MinimapLabels.Name },
                    Assert.Single(trip.Minimaps).Layout);
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                var maps = Assert.IsType<ComboBox>(window.FindName("MinimapList"));
                Assert.Same(Assert.Single(trip.Minimaps), maps.SelectedItem);
                Assert.Equal("Return map", view.SelectedMinimap!.Name);
                Assert.Equal(800, view.SelectedMinimap.Width);
            }
            finally { dialog.Close(); }
            var delete = Assert.IsType<Button>(window.FindName("DeleteLandmarkButton"));
            Assert.True(delete.IsEnabled);
            LandmarkDeletion? pending = null;
            Assert.False(view.DeleteLandmark(review => { pending = review; return false; }));
            Assert.NotNull(pending);
            var prompt = new DeleteLandmarkWindow(pending);
            try
            {
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                var linked = Assert.IsType<ListBox>(prompt.FindName("LinkedList"));
                Assert.Same(view.SelectedMinimap, Assert.Single(linked.Items.Cast<Minimap>()));
                var cancel = Assert.IsType<Button>(prompt.FindName("CancelButton"));
                Assert.True(cancel.IsDefault && cancel.IsCancel);
                var confirm = Assert.IsType<Button>(prompt.FindName("ConfirmButton"));
                Assert.False(confirm.IsDefault);
                Assert.Equal("Delete all listed items", confirm.Content);
            }
            finally { prompt.Close(); }
            Assert.True(view.DeleteLandmark(_ => true));
            await view.FitAsync();
            Assert.Null(view.SelectedMinimap);
            Assert.Empty(view.SavedMinimaps);
            Assert.False(delete.IsEnabled);
            Assert.Empty(Assert.IsType<ComboBox>(window.FindName("SavedList")).Items);
            reader.DistanceInput = "10";
            await reader.FindDistanceAsync();
            reader.LandmarkName = "Blocked";
            reader.CreateLandmark();
            Assert.Single(loaded.Landmarks);
            Assert.NotNull(reader.SelectedVisit);
            Assert.Null(reader.SelectedLandmark);
            reader.ShowIntroCamera = true;
            reader.SeekText = reader.LastIntroFrame.ToString(CultureInfo.CurrentCulture);
            await reader.SeekAsync();
            var final = snapshot.EvaluatePreview(reader.LastIntroFrame, Size);
            renderer.Render(final.Scene, final.Camera, Size, final.State, before);
            reader.Image!.CopyPixels(after, Size.Stride, 0);
            Assert.True(Accuracy.ChannelsMatch(before, after, Accuracy.RenderChannel));
        }
        finally { window.Close(); folder.Delete(true); }
    }
}
