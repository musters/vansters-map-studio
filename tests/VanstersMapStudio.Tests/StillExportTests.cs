using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;
using VanstersMapStudio.Views;
using Xunit;

namespace VanstersMapStudio.Tests;

[Collection("Compiled WPF windows")]
public sealed class StillExportTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Stills ");
    private readonly MainWindowViewModel _shell;
    public StillExportTests() => _shell = CompositionRoot.CreateLocal(At("App")).CreateMainWindowViewModel();
    private string At(string name) => Path.Combine(_folder.FullName, name);
    private static readonly ExportPrompts Prompts = new(_ => throw new InvalidOperationException(), _ => true,
        (_, _) => throw new InvalidOperationException());

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(true);
    }

    private async Task<AdventureProject> OpenAsync(string? attribution = null)
    {
        const double step = 1d / 1024;
        var trip = new AdventureProject("Loop", AdventureActivity.Hiking, "Passes", "North")
        {
            RouteSegments = [[new(-75 - step, 0), new(-75, 0), new(-75 + step, 0),
                new(-75, 0), new(-75 - step, 0)]]
        };
        var geometry = new RouteGeometry(trip);
        var projection = geometry.GetBounds()!.Projection;
        var lookup = RouteOnlyMap.Prepare(geometry, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
        var visits = lookup.Near(projection.Project(new(-75, 0)), 1);
        Assert.Equal(2, visits.Length);
        var later = trip.AddLandmark("Return", visits[1].Occurrence, lookup);
        trip.ApplyMinimap(new Minimap(Guid.NewGuid(), "First", 640, 360, null, visits[0].Occurrence)
            { Layout = MinimapLayout.Default }, null, lookup);
        trip.ApplyMinimap(new Minimap(Guid.NewGuid(), "Second", 640, 360, later.Id, null)
            { Layout = MinimapLayout.Default }, null, lookup);
        var limits = new ResourceLimits(new());
        if (attribution != null)
        {
            await File.WriteAllTextAsync(At("ref.gpx"), """
                <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
                <trk><trkseg><trkpt lon="-75.001" lat="0"/><trkpt lon="-74.999" lat="0"/></trkseg></trk></gpx>
                """);
            await new ReferenceRouteStore(trip, _folder.FullName, limits).ImportAsync(At("ref.gpx"),
                CommercialUseTests.Sample() with { Attribution = attribution }, default);
            trip.ShowReference(trip.ReferenceTerms!);
        }
        string file = At("Trip.vmsproj");
        await new ProjectStorage().SaveAsync(trip, file, limits);
        Assert.True(await _shell.OpenProjectAsync(file, () => true), _shell.OpenError);
        Assert.True(_shell.CanOpenExport);
        return _shell.Project!;
    }

    [Fact]
    [Trait("Category", "EndToEndExport")]
    public async Task DistinctLandmarkVisitsExportTransparentPanelsWithoutVideoTools()
    {
        var trip = await OpenAsync();
        var route = new RouteGeometry(trip);
        var map = RouteOnlyMap.Prepare(route, route.GetBounds()!.Projection, trip.Theme.Current, trip.Layers);
        trip.AddLandmark("Outbound", trip.Minimaps[0].Visit!, map.LandmarkRoute(trip));
        var coordinator = new ExportCoordinator(() => new(), WindowsPng.EncodeAsync,
            _ => throw new InvalidOperationException("Landmark PNG requested video tools."));
        var model = new ExportViewModel(trip, _folder.FullName, 0, coordinator);
        var choices = model.Choices.Where(c => c.LandmarkId != null).ToArray();
        Assert.Equal(2, choices.Length);
        byte[]? previous = null;
        foreach (var choice in choices)
        {
            model.Selected = choice;
            model.Width = "640";
            model.Height = "360";
            string path = At($"{choice.LandmarkId:N}.png");
            Assert.True(await model.ExportAsync(path, Prompts), model.Status);
            var pixels = Read(path, new(640, 360));
            Assert.Equal(0, pixels[3]);
            bool partial = false, opaque = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                partial |= pixels[i] is > 0 and < 255;
                opaque |= pixels[i] == 255;
            }
            Assert.True(partial && opaque);
            if (previous != null) Assert.False(previous.AsSpan().SequenceEqual(pixels));
            previous = pixels;
        }
    }

    private static byte[] Read(string path, FrameSize size)
    {
        using var file = File.OpenRead(path);
        var decoder = new PngBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = Assert.Single(decoder.Frames);
        Assert.Equal(size.Width, frame.PixelWidth);
        Assert.Equal(size.Height, frame.PixelHeight);
        Assert.Equal(PixelFormats.Bgra32, frame.Format);
        var pixels = new byte[size.ByteCount];
        frame.CopyPixels(pixels, size.Stride, 0);
        return pixels;
    }

    [Fact]
    [Trait("Category", "EndToEndExport")]
    public async Task ReopenedVisitMatchesPreviewWithoutPlacementGuidesAndWhiteIsOptional()
    {
        var trip = await OpenAsync();
        var second = trip.Minimaps[1];
        using var viewport = _shell.CreateViewport();
        await viewport.LoadAsync();
        viewport.SelectedMinimap = second;
        using var editor = viewport.OpenMinimap(false)!;
        editor.Placement.Scale = "42";
        editor.Placement.FromLeft = "15";
        editor.Placement.FromBottom = "5";
        await editor.PreviewAsync();
        Assert.Null(editor.Error);
        var expected = new byte[second.Size.ByteCount];
        editor.Preview!.CopyPixels(expected, second.Size.Stride, 0);
        var model = _shell.CreateExport();
        model.Selected = model.Choices.Single(c => c.MinimapId == second.Id);
        Assert.False(model.OpaqueWhite);
        Assert.True(await model.ExportAsync(At("second.png"), Prompts), model.Status);
        var pixels = Read(At("second.png"), second.Size);
        Assert.Equal(0, pixels[3]);
        bool partial = false;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha is > 0 and < 255) partial = true;
            Assert.Equal(expected[i + 3], alpha);
            for (int c = 0; c < 3; c++)
                Assert.InRange(Math.Abs(expected[i + c] - (pixels[i + c] * alpha + 127) / 255), 0, 1);
        }
        Assert.True(partial);
        model.Selected = model.Choices.Single(c => c.MinimapId == trip.Minimaps[0].Id);
        Assert.True(await model.ExportAsync(At("first.png"), Prompts), model.Status);
        var first = Read(At("first.png"), second.Size);
        Assert.False(first.AsSpan().SequenceEqual(pixels));
        model.Selected = model.Choices.Single(c => c.LandmarkId == second.LandmarkId);
        model.Width = "640";
        model.Height = "360";
        Assert.True(await model.ExportAsync(At("landmark.png"), Prompts), model.Status);
        Assert.True(pixels.AsSpan().SequenceEqual(Read(At("landmark.png"), second.Size)));
        model.OpaqueWhite = true;
        Assert.True(await model.ExportAsync(At("opaque.png"), Prompts), model.Status);
        var opaque = Read(At("opaque.png"), second.Size);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            Assert.Equal(255, opaque[i + 3]);
            for (int c = 0; c < 3; c++)
                Assert.Equal(expected[i + c] + 255 - expected[i + 3], opaque[i + c]);
        }
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(At("opaque.png.manifest.json")));
        Assert.True(manifest.RootElement.GetProperty("OpaqueWhite").GetBoolean());
        var source = manifest.RootElement.GetProperty("Composition").GetProperty("Minimap");
        Assert.Equal(JsonValueKind.Null, source.GetProperty("Id").ValueKind);
        Assert.Equal(second.LandmarkId, source.GetProperty("LandmarkId").GetGuid());
        model.Width = "808";
        model.Height = "510";
        Assert.True(await model.ExportAsync(At("custom.png"), Prompts), model.Status);
        Read(At("custom.png"), new(808, 510));
        Assert.Equal(second, trip.Minimaps[1]);
        Assert.False(_shell.HasUnsavedProject);
    }

    [Fact]
    public async Task IntroUsesTimelineAndIndependentResolutionAndDeclinePreservesOutput()
    {
        var trip = await OpenAsync();
        var before = trip.Output;
        _shell.WorkspacePreview!.IntroFrame = 123;
        var model = _shell.CreateExport();
        Assert.Equal("123", model.Frame);
        model.Uhd = true;
        string output = At("frame.png");
        Assert.True(await model.ExportAsync(output, Prompts), model.Status);
        Read(output, new(3840, 2160));
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(output + ".manifest.json"));
        Assert.Equal(123, manifest.RootElement.GetProperty("Output").GetProperty("FirstFrameIndex").GetInt32());
        Assert.Same(before, trip.Output);
        var original = File.ReadAllBytes(output);
        model.Uhd = false;
        Assert.False(await model.ExportAsync(output, Prompts with { ConfirmOverwrite = (_, _) => Task.FromResult(false) }));
        Assert.True(original.AsSpan().SequenceEqual(File.ReadAllBytes(output)));
        model.Frame = "-1";
        Assert.False(await model.ExportAsync(At("bad.png"), Prompts));
        Assert.False(File.Exists(At("bad.png")));
        Assert.True(model.Ready);
    }

    [Fact]
    public async Task ReviewedLayersReachThePngAndCreditsAndCancelPreservesTheSet()
    {
        var trip = await OpenAsync("Trail credit");
        var model = _shell.CreateExport();
        var map = trip.Minimaps[1];
        model.Selected = model.Choices.Single(c => c.MinimapId == map.Id);
        string path = At("trail.png");
        Assert.False(await model.ExportAsync(path, Prompts with { Review = _ => ReviewDecision.Cancel }));
        Assert.Empty(_folder.GetFiles("trail.png*"));
        Assert.True(await model.ExportAsync(path, Prompts with { Review = _ => ReviewDecision.HideLayer }), model.Status);
        var hidden = Read(path, map.Size);
        Assert.DoesNotContain("Trail credit", File.ReadAllText(path + ".credits.txt"));
        var approved = Prompts with
        {
            Review = _ => ReviewDecision.ConfirmCommercialVideoRights,
            ConfirmOverwrite = (_, _) => Task.FromResult(true)
        };
        Assert.True(await model.ExportAsync(path, approved), model.Status);
        Assert.Contains("Trail credit", File.ReadAllText(path + ".credits.txt"));
        Assert.False(hidden.AsSpan().SequenceEqual(Read(path, map.Size)));
        var originals = _folder.GetFiles("trail.png*").ToDictionary(file => file.FullName, file => File.ReadAllBytes(file.FullName));
        Assert.Equal(4, originals.Count);
        model.OpaqueWhite = true;
        Assert.False(await model.ExportAsync(path, approved with
        {
            ConfirmOverwrite = (_, _) =>
            {
                model.Progress!.RequestCancel();
                return Task.FromResult(true);
            }
        }));
        Assert.Equal(ExportStage.Canceled, model.Progress!.Read().Stage);
        foreach (var (file, bytes) in originals)
            Assert.True(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)));
        Assert.Empty(_folder.GetDirectories(".vms-*.pending"));
    }

    [Fact]
    public async Task FailedAttributionAndStaleVisitsCannotPublish()
    {
        var trip = await OpenAsync("Unsupported \U0010FFFF");
        var model = _shell.CreateExport();
        model.Selected = model.Choices.Single(c => c.MinimapId == trip.Minimaps[1].Id);
        string path = At("bad.png");
        Assert.False(await model.ExportAsync(path, Prompts with
            { Review = _ => ReviewDecision.ConfirmCommercialVideoRights }));
        Assert.Contains("Attribution", model.Status);
        Assert.Empty(_folder.GetFiles("bad.png*"));
        Assert.True(trip.TryDeleteLandmark(trip.Landmarks[0], _ => true));
        Assert.False(await model.ExportAsync(path, Prompts));
        Assert.Contains("minimap", model.Status);
        Assert.Empty(_folder.GetFiles("bad.png*"));
    }

    [Fact]
    public async Task CompiledDialogSwitchesInputsAndStartsWithTransparentOutput()
    {
        await OpenAsync();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = _shell.CreateExport();
                var dialog = new ExportWindow(model);
                try
                {
                    dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    var items = (ComboBox)dialog.FindName("Choices");
                    Assert.Equal(6, items.Items.Count);
                    var warning = Assert.IsType<TextBlock>(dialog.FindName("SharingWarning"));
                    Assert.Equal(Visibility.Visible, warning.Visibility);
                    Assert.Contains("Before sharing", warning.Text);
                    Assert.Contains("raw GPX", warning.Text);
                    Assert.Equal(Visibility.Visible, ((StackPanel)dialog.FindName("IntroOptions")).Visibility);
                    items.SelectedIndex = 4;
                    dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(Visibility.Collapsed, ((StackPanel)dialog.FindName("IntroOptions")).Visibility);
                    Assert.Equal(Visibility.Visible, ((StackPanel)dialog.FindName("MapOptions")).Visibility);
                    Assert.Equal("640", ((TextBox)dialog.FindName("WidthInput")).Text);
                    var matte = (CheckBox)dialog.FindName("Opaque");
                    Assert.False(matte.IsChecked);
                    matte.IsChecked = true;
                    Assert.True(model.OpaqueWhite);
                    items.SelectedIndex = 1;
                    dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.True(model.Selected.IsSequence);
                    Assert.Equal(Visibility.Collapsed, ((StackPanel)dialog.FindName("StillOptions")).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((StackPanel)dialog.FindName("MapOptions")).Visibility);
                    Assert.Equal(Visibility.Visible, ((StackPanel)dialog.FindName("SequenceOptions")).Visibility);
                    ((TextBox)dialog.FindName("FolderInput")).Text = "Opening";
                    Assert.Equal("Opening", model.SequenceFolder);
                    items.SelectedIndex = 2;
                    dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.True(model.Selected.IsVideo);
                    Assert.Equal(Visibility.Visible, ((StackPanel)dialog.FindName("VideoOptions")).Visibility);
                    Assert.Equal(Visibility.Collapsed, ((StackPanel)dialog.FindName("SequenceOptions")).Visibility);
                    Assert.False(((Button)dialog.FindName("ExportButton")).IsEnabled);
                    Assert.Contains("ffprobe", model.Selected.Problem);
                    items.SelectedIndex = 0;
                    dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.True(((Button)dialog.FindName("ExportButton")).IsEnabled);
                }
                finally { dialog.Close(); }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }
}
