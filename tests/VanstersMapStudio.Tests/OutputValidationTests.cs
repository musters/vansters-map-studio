using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class OutputValidationTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Inspect output ");
    private static readonly FrameSize Size = new(16, 16);
    private static readonly ResourceLimits Limits = new(new());
    private static readonly VideoSpec Video = new(new(1920, 1080), 6, 30, 1);
    private const string Report = """
        {"streams":[{"codec_type":"video","codec_name":"h264","width":1920,"height":1080,
        "pix_fmt":"yuv420p","avg_frame_rate":"30/1","r_frame_rate":"60/2","nb_frames":"6",
        "nb_read_frames":"6","duration":"0.200000","color_range":"tv","color_space":"bt709",
        "color_transfer":"bt709","color_primaries":"bt709"}],
        "format":{"format_name":"mov,mp4,m4a,3gp,3g2,mj2","duration":"0.200000"}}
        """;
    public void Dispose() => _folder.Delete(true);

    internal static VideoOutputValidator Tools(string encoder)
    {
        string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        void Configure(ProcessStartInfo start)
        {
            if (start.FileName != shell) return;
            string text = start.ArgumentList.Contains("-version") ? "ffprobe version 7.1" : Report;
            start.ArgumentList.Clear();
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", $"'{text}'" })
                start.ArgumentList.Add(arg);
        }
        return new(new(encoder, shell), new VideoToolProbe(Configure, TimeSpan.FromSeconds(10)), Configure);
    }

    internal static void Save(string path, FrameSize size, byte[] pixels)
    {
        using var output = File.Create(path);
        Save(output, size, pixels);
    }

    internal static void Save(Stream output, FrameSize size, byte[] pixels)
    {
        var image = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Bgra32, null, pixels, size.Stride);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }

    private static void Draw(int index, Span<byte> pixels, CancellationToken token)
    {
        pixels.Fill((byte)(index + 1));
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = (byte)(i / 4);
    }

    private string Frame(int index) => Path.Combine(_folder.FullName, PngOutputValidator.FrameName(index));
    private Task Check(int? count = 3, int still = 0, CancellationToken token = default) =>
        PngOutputValidator.ValidateAsync(count == null ? Frame(0) : _folder.FullName, Size, Limits, Draw, count, still, token);

    [Fact]
    public async Task DecodesEveryFrameAndRejectsWrongOrderNamesAndCount()
    {
        byte[] pixels = new byte[Size.ByteCount];
        for (int i = 2; i >= 0; i--)
        {
            Draw(i, pixels, default);
            Save(Frame(i), Size, pixels);
        }
        await Check();
        await Check(null);
        await Assert.ThrowsAsync<InvalidDataException>(() => Check(4));
        await Assert.ThrowsAsync<InvalidDataException>(() => Check(2));
        File.Move(Frame(2), Frame(3));
        await Assert.ThrowsAsync<InvalidDataException>(() => Check());
        File.Move(Frame(3), Frame(2));
        File.Copy(Frame(0), Frame(1), true);
        await Assert.ThrowsAsync<InvalidDataException>(() => Check());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Check(token: new CancellationToken(true)));
    }

    [Fact]
    public async Task RejectsEmbeddedTextEvenWhenPngPixelsMatch()
    {
        byte[] pixels = new byte[Size.ByteCount];
        Draw(0, pixels, default);
        Save(Frame(0), Size, pixels);
        byte[] png = File.ReadAllBytes(Frame(0));
        // Valid tEXt chunk with a synthetic GPS value and CRC, inserted before IEND.
        byte[] text = Convert.FromHexString("0000000f74455874475053002d37352e31323334353637f22ac479");
        File.WriteAllBytes(Frame(0), [.. png[..^12], .. text, .. png[^12..]]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Check(null));
        Assert.Contains("metadata", error.Message);
    }

    [Fact]
    public async Task RejectsAlteredAlphaRgbSizeAndTruncatedPng()
    {
        byte[] pixels = new byte[Size.ByteCount];
        Draw(4, pixels, default);
        Save(Frame(0), Size, pixels);
        await Check(null, 4);
        foreach (int offset in new[] { 3, 88 })
        {
            pixels[offset] ^= 1;
            Save(Frame(0), Size, pixels);
            await Assert.ThrowsAsync<InvalidDataException>(() => Check(null, 4));
            pixels[offset] ^= 1;
        }
        Save(Frame(0), new(8, 8), pixels);
        await Assert.ThrowsAsync<InvalidDataException>(() => Check(null, 4));
        Save(Frame(0), Size, pixels);
        using (var file = File.OpenWrite(Frame(0))) file.SetLength(file.Length - 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => Check(null, 4));
    }

    [Theory]
    [InlineData("\"format_name\"", "\"tags\":{\"location-eng\":\"+46-075/\"},\"format_name\"")]
    [InlineData("\"codec_name\"", "\"tags\":{\"com.apple.quicktime.location.ISO6709\":\"+46-075/\"},\"codec_name\"")]
    [InlineData("\"codec_name\"", "\"tags\":{\"GPSLatitude\":\"46\"},\"codec_name\"")]
    [InlineData("1920", "1280")]
    [InlineData("1080", "720")]
    [InlineData("h264", "hevc")]
    [InlineData("yuv420p", "yuv444p")]
    [InlineData("30/1", "30000/1001")]
    [InlineData("60/2", "0/0")]
    [InlineData("nb_read_frames", "absent")]
    [InlineData("nb_frames", "absent")]
    [InlineData("0.200000", "0.166667")]
    [InlineData("tv", "pc")]
    [InlineData("bt709", "smpte2084")]
    [InlineData("mp4", "avi")]
    [InlineData("streams", "missing")]
    public void RejectsIncorrectVideoMetadata(string field, string replacement)
    {
        void CheckReport(string report) => VideoOutputValidator.CheckReport(System.Text.Encoding.UTF8.GetBytes(report), Video);
        CheckReport(Report);
        Assert.Throws<InvalidDataException>(() => CheckReport(Report.Replace(field, replacement)));
    }

    [Fact]
    public void SampleComparisonRejectsWrongPicture()
    {
        var reference = new byte[Size.ByteCount];
        var frame = new byte[Size.ByteCount / 8 * 3];
        frame.AsSpan().Fill(128);
        frame.AsSpan(0, Size.ByteCount / 4).Fill(16);
        VideoOutputValidator.CheckSample(Size, frame, reference, 0, default);
        frame.AsSpan(0, Size.ByteCount / 4).Fill(235);
        Assert.Throws<InvalidDataException>(() => VideoOutputValidator.CheckSample(Size, frame, reference, 0, default));
    }

    [Fact]
    public void RejectsSmallCorruptedRegionDespiteLowGlobalError()
    {
        var size = new FrameSize(512, 512);
        var frame = new byte[size.ByteCount / 8 * 3];
        frame.AsSpan().Fill(128);
        frame.AsSpan(0, size.ByteCount / 4).Fill(16);
        for (int row = 0; row < 32; row++) frame.AsSpan(row * size.Width, 32).Fill(235);
        Assert.Throws<InvalidDataException>(() =>
            VideoOutputValidator.CheckSample(size, frame, new byte[size.ByteCount], 3, default));
    }

    [Fact]
    public void AcceptsFractionalRatesAndRoundedContainerDuration()
    {
        var fractional = Report.Replace("30/1", "30000/1001").Replace("60/2", "30000/1001")
            .Replace("0.200000", "0.200200").Replace("0.200200\"}}", "0.201000\"}}");
        VideoOutputValidator.CheckReport(System.Text.Encoding.UTF8.GetBytes(fractional),
            new(Video.Size, 6, 30000, 1001));
    }

    [Fact]
    public async Task RejectsMissingVideoToolsBeforeReadingMedia()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => new VideoOutputValidator(new()).ValidateAsync(
            "unused.mp4", Video, Draw, default));
    }

    private sealed class CheckedTools : IVideoToolProbe
    {
        public Task<VideoTools> CheckAsync(string ffmpegPath, string ffprobePath, CancellationToken token) =>
            Task.FromResult(new VideoTools(new("7", null), new("7", null)));
    }

    [Theory(Timeout = 30000)]
    [InlineData("error")]
    [InlineData("exit")]
    [InlineData("oversize")]
    [InlineData("cancel")]
    [InlineData("short decode")]
    public async Task RejectsToolErrorsAndJoinsCanceledInspection(string mode)
    {
        string shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        string path = Path.Combine(_folder.FullName, "inspect.mp4");
        File.WriteAllBytes(path, "0000ftypisom"u8.ToArray());
        string signal = Path.Combine(_folder.FullName, "running");
        int starts = 0;
        var validator = new VideoOutputValidator(new(shell, shell), new CheckedTools(), start =>
        {
            bool inspect = ++starts == 1;
            if (!inspect)
            {
                Assert.DoesNotContain("-vsync", start.ArgumentList);
                Assert.Contains("select='eq(n,0)+eq(n,3)+eq(n,5)',setpts=N/FRAME_RATE/TB", start.ArgumentList);
            }
            string script = mode switch
            {
                "error" => $"[Console]::Error.Write('private' * 50000); '{Report}'",
                "exit" => $"'{Report}'; exit 3",
                "oversize" => "[Console]::Write('x' * 200000)",
                "cancel" => "[IO.File]::WriteAllText($env:SIGNAL + '.tmp', [string]$PID); " +
                    "[IO.File]::Move($env:SIGNAL + '.tmp', $env:SIGNAL); Start-Sleep -Seconds 60",
                _ => inspect ? $"'{Report}'" : "'truncated'"
            };
            start.Environment["SIGNAL"] = signal;
            start.ArgumentList.Clear();
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
                start.ArgumentList.Add(arg);
        });
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var job = validator.ValidateAsync(path, Video, Draw, cancel.Token);
        if (mode == "cancel")
        {
            while (!File.Exists(signal)) await Task.Delay(20, cancel.Token);
            using var process = Process.GetProcessById(int.Parse(File.ReadAllText(signal)));
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
            Assert.True(process.HasExited);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => job);
            Assert.DoesNotContain("private", error.ToString());
            Assert.DoesNotContain(_folder.FullName, error.ToString());
        }
        Assert.Equal(mode == "short decode" ? 2 : 1, starts);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task BadPngCannotReachOverwritePromptOrReplaceExistingMedia()
    {
        string path = Frame(0);
        File.WriteAllText(path, "original");
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        var progress = new ExportProgress();
        await Assert.ThrowsAsync<InvalidDataException>(() => ExportSnapshot.RunAsync(project, _folder.FullName,
            Limits, null, _ => throw new InvalidOperationException(), (job, _) => job.PublishAsync(path,
                (stage, token) =>
                {
                    job.RenderPng(0, new byte[job.Size.ByteCount]);
                    return File.WriteAllTextAsync(stage, "invalid", token);
                },
                (_, _) => throw new InvalidOperationException()), kind: OutputKind.IntroPng,
            progress: progress, confirmLarge: _ => true));
        Assert.Equal(ExportStage.Failed, progress.Read().Stage);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Single(_folder.GetFileSystemInfos());
    }
}
