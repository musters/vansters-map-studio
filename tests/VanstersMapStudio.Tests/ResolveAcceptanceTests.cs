using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace VanstersMapStudio.Tests;

public sealed class ResolveAcceptanceTests(ITestOutputHelper output)
{
    private static readonly FrameSize Uhd = new(3840, 2160);
    private static readonly FrameSize Panel = new(960, 720);

    [Fact]
    public async Task PrepareSyntheticProjectAndReferenceFrames()
    {
        string? parent = Environment.GetEnvironmentVariable("VMS_RESOLVE_FIXTURES");
        bool retain = !string.IsNullOrWhiteSpace(parent);
        var folder = retain
            ? Directory.CreateDirectory(Path.Combine(parent!, $"Resolve-{Guid.NewGuid():N}"))
            : Directory.CreateTempSubdirectory("Resolve-");
        string At(string name) => Path.Combine(folder.FullName, name);
        try
        {
            if (retain) output.WriteLine($"Resolve fixtures in {folder.FullName}");
            var settings = new AppSettings();
            var limits = new ResourceLimits(settings);
            var trip = new AdventureProject("Synthetic hike", AdventureActivity.Hiking, "North Ridge", "Test Lake");
            string source = At("Synthetic.gpx");
            // Exercise the same synthetic track shipped with the first-video guide.
            await using (var sample = typeof(ResolveAcceptanceTests).Assembly.GetManifestResourceStream("North-Ridge.gpx"))
            {
                Assert.NotNull(sample);
                await using var file = new FileStream(source, FileMode.CreateNew, FileAccess.Write);
                await sample.CopyToAsync(file);
            }
            trip.ImportRecording(await new RecordingImporter().ImportAsync(source, folder.FullName, trip.Grid, limits, default));
            trip.SetOutput(12m, new(IntroResolution.UHD, 30, 1, Panel.Width, Panel.Height, ExportPreset.Default.Control));
            var route = new RouteGeometry(trip);
            var projection = route.GetBounds()!.Projection;
            var lookup = RouteOnlyMap.Prepare(route, projection, trip.Theme.Current, trip.Layers).LandmarkRoute(trip);
            var visit = Assert.Single(lookup.Near(projection.Project(new Wgs84Point(-75, 46.002)), 1));
            var landmark = trip.AddLandmark("Lookout", visit.Occurrence, lookup);
            var storage = new ProjectStorage();
            string project = At("North Ridge.vmsproj");
            await storage.SaveAsync(trip, project, limits);
            var reopened = (await storage.OpenAsync(project, limits)).Project;
            Assert.Equal(6, Assert.Single(reopened.RouteSegments).Length);
            Assert.Equal("Lookout", Assert.Single(reopened.Landmarks).Name);
            Assert.Equal(360, reopened.Intro.FrameCount);
            Assert.Equal(Uhd, reopened.Output.Preset.IntroSize);
            var position = OverlayPlacement.Calculate(Panel, Uhd, reopened.Margins, 100, 0, 0);
            Assert.Equal(192, position.Left);
            Assert.Equal(1332, position.Top);

            var coordinator = new ExportCoordinator(() => settings, WindowsPng.EncodeAsync);
            var prompts = new ExportPrompts(_ => throw new InvalidOperationException(), _ => true,
                (_, _) => throw new InvalidOperationException());
            async Task Publish(ExportRequest request)
            {
                var result = await coordinator.ExportAsync(reopened, folder.FullName, request, prompts, new());
                Assert.True(result.Committed);
                Assert.True(File.Exists(request.Destination + ".manifest.json"));
            }

            string png = At("Lookout.png");
            await Publish(new(OutputKind.MinimapPng, png, Still: new(Panel, LandmarkId: landmark.Id)));
            CheckPanel(png);
            foreach (int index in new[] { 0, 180, 359 })
            {
                string path = At(FormattableString.Invariant($"Reference-{index:D3}.png"));
                await Publish(new(OutputKind.IntroPng, path, FrameIndex: index, Still: new(Uhd)));
                using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(path + ".manifest.json"));
                var frame = manifest.RootElement.GetProperty("Output");
                Assert.Equal(index, frame.GetProperty("FirstFrameIndex").GetInt32());
                Assert.Equal(Uhd.Width, frame.GetProperty("Width").GetInt32());
                Assert.Equal(Uhd.Height, frame.GetProperty("Height").GetInt32());
            }

            if (!retain) return;

            string? encoder = Environment.GetEnvironmentVariable("VMS_TEST_FFMPEG");
            string? probe = Environment.GetEnvironmentVariable("VMS_TEST_FFPROBE");
            if (string.IsNullOrWhiteSpace(encoder) || string.IsNullOrWhiteSpace(probe))
            {
                output.WriteLine("MP4 pending. Set both video tool paths or export from the saved project.");
                return;
            }
            settings = new AppSettings(encoder, probe);
            await Publish(new(OutputKind.Video, At("North Ridge.mp4")));
        }
        finally
        {
            if (!retain) folder.Delete(true);
        }
    }

    private static void CheckPanel(string path)
    {
        using var stream = File.OpenRead(path);
        var image = Assert.Single(new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad).Frames);
        Assert.Equal(Panel.Width, image.PixelWidth);
        Assert.Equal(Panel.Height, image.PixelHeight);
        Assert.Equal(PixelFormats.Bgra32, image.Format);
        var pixels = new byte[Panel.ByteCount];
        image.CopyPixels(pixels, Panel.Stride, 0);
        Assert.Equal(0, pixels[3]);
        Assert.Equal(255, pixels[Panel.ByteCount / 2 + Panel.Stride / 2 + 3]);
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] is > 0 and < 255) return;
        Assert.Fail("Expected antialiased panel edges.");
    }
}
