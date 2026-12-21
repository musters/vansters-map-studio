using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed partial class EncoderTests(Xunit.Abstractions.ITestOutputHelper report) : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("Video test ");
    private string Output => Path.Combine(_directory.FullName, "movie.mp4");
    private static readonly VideoSpec Video = new(new(32, 32), 3, 30000, 1001);
    private const string ToolVariable = "VMS_TEST_FFMPEG";
    public void Dispose() => _directory.Delete(true);

    private static ValueTask<ReadOnlyMemory<byte>> Frame(int index, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] pixels = new byte[Video.Size.ByteCount];
        for (int offset = 0; offset < pixels.Length; offset += FrameSize.BytesPerPixel)
        {
            pixels[offset + index] = 255;
            pixels[offset + 3] = 255;
        }
        return new(pixels);
    }

    // Use a real redirected child process so pipe capacity, shutdown and exit codes are exercised.
    private static FFmpegEncoder Fake(string script) => new(@"C:\Tools\ffmpeg.exe", start =>
    {
        Assert.Contains("30000/1001", start.ArgumentList);
        Assert.Contains("libx264", start.ArgumentList);
        Assert.Contains("bgra", start.ArgumentList);
        Assert.Contains("-vf", start.ArgumentList);
        Assert.EndsWith("format=yuv420p,setparams=range=tv:color_primaries=bt709:color_trc=bt709:colorspace=bt709",
            start.ArgumentList[start.ArgumentList.IndexOf("-vf") + 1]);
        foreach (string option in new[] { "-map_metadata", "-map_chapters" })
        {
            Assert.Contains(option, start.ArgumentList);
            Assert.Equal("-1", start.ArgumentList[start.ArgumentList.IndexOf(option) + 1]);
        }
        foreach (string option in new[] { "-colorspace", "-color_primaries", "-color_trc", "-color_range" })
        {
            Assert.Contains(option, start.ArgumentList);
            Assert.Equal(option == "-color_range" ? "tv" : "bt709", start.ArgumentList[start.ArgumentList.IndexOf(option) + 1]);
        }
        start.Environment["STAGE"] = start.ArgumentList[^1];
        start.FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        start.ArgumentList.Clear();
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; " + script })
            start.ArgumentList.Add(arg);
    });

    private const string CopyInput = """
        $output = [IO.File]::Create($env:STAGE)
        [Console]::OpenStandardInput().CopyTo($output)
        $output.Dispose()
        """;

    [Fact(Timeout = 30000)]
    public async Task StreamsFramesInOrderDespiteFullDiagnosticPipe()
    {
        var encoder = Fake("[Console]::Error.Write('X' * 262144); " + CopyInput + "; 'frame=3'");
        await encoder.EncodeAsync(Video, Frame, Output);
        byte[] result = File.ReadAllBytes(Output);
        Assert.Equal(Video.Size.ByteCount * Video.FrameCount, result.Length);
        for (int i = 0; i < Video.FrameCount; i++)
        {
            var expected = await Frame(i, default);
            Assert.True(expected.Span.SequenceEqual(result.AsSpan(i * expected.Length, expected.Length)));
        }
        Assert.Single(_directory.GetFiles());
    }

    [Theory(Timeout = 30000)]
    [InlineData("exit 7", "exit 7")]
    [InlineData("'frame=1'", "all requested frames")]
    public async Task RejectsFailureAndIncompleteSuccessWithoutExposingDiagnostics(string finish, string message)
    {
        var encoder = Fake(CopyInput + "; [Console]::Error.WriteLine('C:\\private 45.123'); " + finish);
        var error = await Assert.ThrowsAsync<EncoderException>(() => encoder.EncodeAsync(Video, Frame, Output));
        Assert.Contains(message, error.Message);
        Assert.DoesNotContain("private", error.ToString());
        Assert.DoesNotContain("45.123", error.ToString());
        Assert.Empty(_directory.GetFiles());
    }

    [Fact(Timeout = 30000)]
    public async Task EarlyExitWhileWritingCannotPublish()
    {
        var video = Video with { Size = new(1024, 1024) };
        var encoder = Fake("[IO.File]::WriteAllText($env:STAGE,'partial'); exit 9");
        await Assert.ThrowsAsync<EncoderException>(() =>
            encoder.EncodeAsync(video, (_, _) => new(new byte[video.Size.ByteCount]), Output));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact(Timeout = 30000)]
    public async Task BrokenPipeReleasesStreamAndDiscardsPartialOutput()
    {
        var video = Video with { Size = new(1024, 1024) };
        var encoder = Fake("[IO.File]::WriteAllText($env:STAGE,'partial'); exit 9");
        await Assert.ThrowsAsync<EncoderException>(() =>
            FrameStream.EncodeAsync(video, (_, pixels, _) => pixels.Clear(), encoder, Output));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact(Timeout = 30000)]
    public async Task CancellationUnblocksWriter()
    {
        using var cancel = new CancellationTokenSource();
        var video = Video with { Size = new(1024, 1024) };
        var encoder = Fake("Start-Sleep -Seconds 120");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => encoder.EncodeAsync(video, (_, _) =>
        {
            cancel.CancelAfter(TimeSpan.FromMilliseconds(300));
            return new(new byte[video.Size.ByteCount]);
        }, Output, cancel.Token));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public async Task PreservesExistingOutput()
    {
        File.WriteAllText(Output, "original");
        await Assert.ThrowsAsync<EncoderException>(() => Fake("exit 1").EncodeAsync(Video, Frame, Output));
        Assert.Equal("original", File.ReadAllText(Output));
    }

    [Fact(Timeout = 30000)]
    public async Task FailedSourceStopsProcessAndRedactsInputPath()
    {
        var encoder = Fake(CopyInput);
        var error = await Assert.ThrowsAsync<EncoderException>(() => encoder.EncodeAsync(Video,
            (_, _) => throw new IOException(@"C:\private.gpx"), Output));
        Assert.Contains("frame 0", error.Message);
        Assert.DoesNotContain("private", error.ToString());
        Assert.Empty(_directory.GetFiles());
    }

    [InstalledEncoderFact(Timeout = 30000)]
    public Task SnapshotStreamsThroughTheRealEncoderWithoutRetainingASequence() =>
        PublishVideo(OutputValidationTests.Tools(Environment.GetEnvironmentVariable(ToolVariable)!));

    private sealed class InstalledVideoToolsFactAttribute : FactAttribute
    {
        public InstalledVideoToolsFactAttribute()
        {
            bool encoder = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ToolVariable));
            bool inspector = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VMS_TEST_FFPROBE"));
            if (!encoder || !inspector)
            {
                string missing = encoder ? "VMS_TEST_FFPROBE" : inspector ? ToolVariable : "VMS_TEST_FFMPEG and VMS_TEST_FFPROBE";
                Skip = $"Real MP4 export requires {missing} set to trusted local tools.";
            }
        }
    }

    [Trait("Category", "EndToEndExport")]
    [InstalledVideoToolsFact(Timeout = 60000)]
    public Task PublishWithInstalledFfmpegAndFfprobe() => PublishVideo(new VideoOutputValidator(new(
        Environment.GetEnvironmentVariable(ToolVariable)!, Environment.GetEnvironmentVariable("VMS_TEST_FFPROBE")!)));

    private async Task PublishVideo(VideoOutputValidator validator)
    {
        var project = new AdventureProject("Loop", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        project.SetOutput(0.2m, ExportPreset.Default);
        var encoder = new FFmpegEncoder(Environment.GetEnvironmentVariable(ToolVariable)!);
        var progress = new ExportProgress();
        var coordinator = new ExportCoordinator(() => new(), (_, _, _, _) => throw new InvalidOperationException(),
            _ => (encoder, validator));
        var result = await coordinator.ExportAsync(project, _directory.FullName, new(OutputKind.Video, Output),
            new(_ => throw new InvalidOperationException(), _ => true, (_, _) => throw new InvalidOperationException()),
            progress);
        Assert.True(result.Committed);
        Assert.Equal(ExportStage.Finished, progress.Read().Stage);
        Assert.Equal(6, progress.Read().Rendered);
        Assert.True(new FileInfo(Output).Length > 0);
        Assert.True(File.Exists(Output + ".credits.txt"));
        Assert.True(File.Exists(Output + ".credits.json"));
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Output + ".manifest.json"));
        var root = manifest.RootElement;
        Assert.Equal(6, root.GetProperty("Output").GetProperty("FrameCount").GetInt32());
        Assert.Equal("libx264", root.GetProperty("Encoder").GetProperty("Codec").GetString());
        Assert.NotEmpty(root.GetProperty("Encoder").GetProperty("Version").GetString()!);
        Assert.Equal("Quality", root.GetProperty("Encoder").GetProperty("Control").GetProperty("Mode").GetString());
        Assert.DoesNotContain(_directory.Name, root.GetRawText());
        Assert.DoesNotContain("ffmpeg.exe", root.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, _directory.GetFileSystemInfos().Length);

        // Inspect the published file against independent fixture values, including
        // which frames actually reach the decoded-pixel comparison.
        var expected = new VideoSpec(new(1920, 1080), 6, 30, 1);
        var sampled = new System.Collections.Generic.List<int>();
        Assert.True(await ExportSnapshot.RunAsync(project, _directory.FullName, new ResourceLimits(new()), null,
            _ => throw new InvalidOperationException(), async (snapshot, token) =>
            {
                await validator.ValidateAsync(Output, expected, (index, pixels, stop) =>
                {
                    stop.ThrowIfCancellationRequested();
                    snapshot.RenderIntro(index, pixels);
                    sampled.Add(index);
                }, token);
            }));
        Assert.Equal(new[] { 0, 3, 5 }, sampled);
    }

    internal sealed class InstalledEncoderFactAttribute : FactAttribute
    {
        public InstalledEncoderFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ToolVariable)))
                Skip = $"Set {ToolVariable} to a local FFmpeg executable with libx264.";
        }
    }

    [InstalledEncoderFact(Timeout = 30000)]
    public async Task RealEncoderReceivesFrozenFramesAcrossMidStreamEdits()
    {
        var project = new AdventureProject("Lake", AdventureActivity.Hiking, "Falls", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        project.SetOutput(0.2m, ExportPreset.Default);
        var encoder = new FFmpegEncoder(Environment.GetEnvironmentVariable(ToolVariable)!);
        int count = 0;
        Assert.True(await ExportSnapshot.RunAsync(project, _directory.FullName, new ResourceLimits(new()), null,
            _ => throw new InvalidOperationException(), async (job, token) =>
            {
                var expected = new byte[job.Size.ByteCount];
                var buffer = new byte[job.Size.ByteCount];
                int last = job.Output.Timing.LastFrameIndex;
                job.RenderIntro(last, expected);
                await encoder.EncodeAsync(job.Output.Video, (index, cancellation) =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    Assert.Equal(count++, index);
                    if (index == 1)
                    {
                        project.Theme.SetOverrides(new() { Background = new(0, 255, 0) });
                        project.SetLabels(project.Labels with { Title = "Later edit" });
                        project.SetOutput(12, ExportPreset.Default);
                    }
                    job.RenderIntro(index, buffer);
                    if (index == last) Assert.True(expected.AsSpan().SequenceEqual(buffer));
                    return new ValueTask<ReadOnlyMemory<byte>>(buffer);
                }, Output, token);
            }));
        Assert.Equal(6, count);
        Assert.True(new FileInfo(Output).Length > 0);
    }

    [InstalledEncoderFact(Timeout = 30000)]
    public async Task AppliedPresetsDriveBothRealEncoderModesAndOnlyTheRoundedFrames()
    {
        var path = Environment.GetEnvironmentVariable(ToolVariable)!;
        foreach (var resolution in new[] { IntroResolution.HD, IntroResolution.UHD })
        {
            bool quality = resolution == IntroResolution.HD;
            var preset = new ExportPreset(resolution, 30000, 1001, 960, 720,
                quality ? new(RateMode.Quality, 18) : new(RateMode.Bitrate, 40));
            var output = new ProjectOutput(0.1m, preset);
            var video = output.Video;
            var encoder = new FFmpegEncoder(path, start =>
            {
                var args = start.ArgumentList;
                Assert.Contains(quality ? "1920x1080" : "3840x2160", args);
                Assert.Contains("30000/1001", args);
                Assert.DoesNotContain(quality ? "-b:v" : "-crf", args);
                string option = quality ? "-crf" : "-b:v";
                Assert.Contains(option, args);
                Assert.Equal(quality ? "18" : "40M", args[args.IndexOf(option) + 1]);
            });
            var pixels = new byte[video.Size.ByteCount];
            for (int i = 3; i < pixels.Length; i += FrameSize.BytesPerPixel) pixels[i] = 255;
            int next = 0;
            var destination = Path.Combine(_directory.FullName, $"{resolution}.mp4");
            await encoder.EncodeAsync(video, (index, _) =>
            {
                Assert.Equal(next++, index);
                return new(pixels);
            }, destination);
            Assert.Equal(3, next);
            Assert.Equal(output.Timing.LastFrameIndex, next - 1);
            Assert.True(new FileInfo(destination).Length > 0);
        }
    }

    [InstalledEncoderFact(Timeout = 30000)]
    public async Task RealEncoderPreservesBlueGreenRedFrameOrder()
    {
        string path = Environment.GetEnvironmentVariable(ToolVariable)!;
        var tools = await new VideoToolProbe().CheckAsync(path, "", default);
        Assert.True(tools.CanEncodeH264, tools.FFmpeg.Problem);
        Assert.False(tools.CanInspectVideo);
        await new FFmpegEncoder(path).EncodeAsync(Video, Frame, Output);
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "-nostdin", "-v", "error", "-i", Output, "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1" }
        };
        using var decoder = Process.Start(start)!;
        var drain = decoder.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var decoded = new MemoryStream();
        await decoder.StandardOutput.BaseStream.CopyToAsync(decoded);
        await Task.WhenAll(drain, decoder.WaitForExitAsync());
        Assert.Equal(0, decoder.ExitCode);
        Assert.Equal(Video.FrameCount * Video.Size.ByteCount, decoded.Length);
        byte[] pixels = decoded.ToArray();
        for (int i = 0; i < Video.FrameCount; i++)
        {
            int offset = i * Video.Size.ByteCount;
            Assert.InRange(pixels[offset + i], 240, 255);
            Assert.InRange(pixels[offset + (i + 1) % 3], 0, 15);
            Assert.InRange(pixels[offset + (i + 2) % 3], 0, 15);
        }
    }
}
