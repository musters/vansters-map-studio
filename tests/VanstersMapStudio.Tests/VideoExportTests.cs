using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class VideoExportTests(Xunit.Abstractions.ITestOutputHelper report) : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("MP4 workflow ");
    private readonly AdventureProject _project = new("Lake", AdventureActivity.Hiking, "Trail", "North")
    {
        RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
    };
    private static readonly ExportPrompts Prompts = new(_ => throw new InvalidOperationException(), _ => true,
        (_, _) => throw new InvalidOperationException());
    private string Output => Path.Combine(_folder.FullName, "Intro.mp4");
    public void Dispose() => _folder.Delete(true);

    private ExportViewModel Video(ExportCoordinator coordinator)
    {
        var model = new ExportViewModel(_project, _folder.FullName, 3, coordinator);
        model.Selected = model.Choices.Single(item => item.IsVideo);
        return model;
    }

    [Theory]
    [InlineData("", "", "FFmpeg")]
    [InlineData(@"C:\Tools\ffmpeg.exe", "", "ffprobe")]
    [InlineData("", @"C:\Tools\ffprobe.exe", "FFmpeg")]
    public async Task MissingPathsDisableOnlyVideo(string encoder, string probe, string tool)
    {
        var model = Video(new(() => new(encoder, probe), WindowsPng.EncodeAsync));
        Assert.False(model.Selected.Available);
        Assert.Contains(tool, model.Selected.Problem);
        Assert.All(model.Choices.Where(item => !item.IsVideo), item => Assert.True(item.Available));
        Assert.False(await model.ExportAsync(Output, Prompts));
        Assert.Null(model.Progress);
        Assert.Empty(_folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task TransparentLayerAndMissingExecutablesFailBeforeWriting()
    {
        var settings = new AppSettings(Path.Combine(_folder.FullName, "ffmpeg.exe"),
            Path.Combine(_folder.FullName, "ffprobe.exe"));
        var coordinator = new ExportCoordinator(() => settings, WindowsPng.EncodeAsync);
        _project.SetLayers(_project.Layers with { Background = new(true, 99) });
        var model = Video(coordinator);
        Assert.False(await model.ExportAsync(Output, Prompts));
        Assert.Contains("100%", model.Status);
        Assert.Null(model.Progress);
        _project.SetLayers(_project.Layers with { Background = LayerDisplay.Full });
        _project.Theme.SetOverrides(new() { Background = new(20, 30, 40, 100) });
        Assert.False(Video(coordinator).Selected.Available);
        _project.Theme.SetOverrides(new() { Background = new(20, 30, 40) });
        model = Video(coordinator);
        Assert.False(await model.ExportAsync(Output, Prompts));
        Assert.Contains("FFmpeg", model.Status);
        Assert.Contains("Settings", model.Status);
        Assert.Equal(0, model.Progress!.Read().Rendered);
        Assert.True(model.Ready);
        Assert.Empty(_folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task OddDimensionsNeverStartAnEncoder()
    {
        var encoder = new FFmpegEncoder(@"C:\Tools\ffmpeg.exe", _ => throw new InvalidOperationException());
        foreach (var size in new FrameSize[] { new(1919, 1080), new(1920, 1079) })
            await Assert.ThrowsAsync<ArgumentException>(() => encoder.EncodeAsync(new(size, 6, 30, 1),
                (_, _) => throw new InvalidOperationException(), Output));
        Assert.Empty(_folder.GetFileSystemInfos());
    }

    [EncoderTests.InstalledEncoderFact(Timeout = 30000)]
    public async Task MissingInspectorPreservesPreviousVideoWithoutStartingFrames()
    {
        string ffmpeg = Environment.GetEnvironmentVariable("VMS_TEST_FFMPEG")!;
        var settings = new AppSettings(ffmpeg, Path.Combine(_folder.FullName, "ffprobe.exe"));
        var model = Video(new(() => settings, WindowsPng.EncodeAsync));
        File.WriteAllText(Output, "previous");
        Assert.False(await model.ExportAsync(Output, Prompts));
        Assert.Contains("ffprobe", model.Status);
        Assert.Contains("Settings", model.Status);
        Assert.Equal(0, model.Progress!.Read().Rendered);
        Assert.Equal("previous", File.ReadAllText(Output));
        Assert.Single(_folder.GetFileSystemInfos());
    }

    [EncoderTests.InstalledEncoderFact(Timeout = 60000)]
    public async Task AppliedQualityAndBitrateReachRealEncoderAndManifest()
    {
        string ffmpeg = Environment.GetEnvironmentVariable("VMS_TEST_FFMPEG")!;
        string? inspector = Environment.GetEnvironmentVariable("VMS_TEST_FFPROBE");
        var coordinator = string.IsNullOrEmpty(inspector)
            ? new ExportCoordinator(() => new(ffmpeg, @"C:\Tools\ffprobe.exe"), WindowsPng.EncodeAsync,
                _ => (new FFmpegEncoder(ffmpeg), OutputValidationTests.Tools(ffmpeg)))
            : new ExportCoordinator(() => new(ffmpeg, inspector), WindowsPng.EncodeAsync);
        byte[]? quality = null;
        foreach (var control in new VideoRateControl[] { new(RateMode.Quality, 18), new(RateMode.Bitrate, 8) })
        {
            _project.SetOutput(0.2m, new(IntroResolution.HD, 30, 1, 960, 720, control));
            var model = Video(coordinator);
            Assert.True(model.Selected.Available);
            Assert.Contains(control.Mode == RateMode.Quality ? "CRF 18" : "8 Mb/s", model.VideoSummary);
            model.Frame = "-1";
            model.Uhd = true;
            model.OpaqueWhite = true;
            string path = Path.Combine(_folder.FullName, control.Mode + ".mp4");
            Assert.True(await model.ExportAsync(path, Prompts), model.Status);
            Assert.Equal(ExportStage.Finished, model.Progress!.Read().Stage);
            Assert.Equal(6, model.Progress.Read().Rendered);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path + ".manifest.json"));
            var output = doc.RootElement.GetProperty("Output");
            Assert.Equal("BT.709 limited yuv420p", output.GetProperty("Color").GetString());
            Assert.Equal(1920, output.GetProperty("Width").GetInt32());
            Assert.Equal(0, output.GetProperty("FirstFrameIndex").GetInt32());
            var recorded = doc.RootElement.GetProperty("Encoder").GetProperty("Control");
            Assert.Equal(control.Mode.ToString(), recorded.GetProperty("Mode").GetString());
            Assert.Equal(control.Value, recorded.GetProperty("Value").GetInt32());
            byte[] bytes = File.ReadAllBytes(path);
            report.WriteLine($"HD comparison {control.Mode} {control.Value} produced {bytes.Length} bytes.");
            if (quality == null) quality = bytes;
            else Assert.False(quality.AsSpan().SequenceEqual(bytes));
        }
    }
}
