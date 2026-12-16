using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class VideoToolTests
{
    private static readonly string Shell = Path.Combine(Environment.SystemDirectory,
        @"WindowsPowerShell\v1.0\powershell.exe");

    private static VideoToolProbe Fake(string version, string encoders = "", int seconds = 10) =>
        new(start =>
        {
            string script = start.ArgumentList[1] == "-version" ? version : encoders;
            start.ArgumentList.Clear();
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
                start.ArgumentList.Add(arg);
        }, TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task MissingAndNetworkPathsNeverRun()
    {
        var probe = new VideoToolProbe(_ => throw new Exception("Unexpected execution"), TimeSpan.FromSeconds(5));
        var result = await probe.CheckAsync(@"\\server\bin\ffmpeg.exe", @"C:\missing-tool\ffprobe.exe", default);
        Assert.False(result.CanEncodeH264);
        Assert.False(result.CanInspectVideo);
        Assert.Contains("local", result.FFmpeg.Problem);
        Assert.Contains("ffprobe.exe", result.FFprobe.Problem);
    }

    [Fact(Timeout = 30000)]
    public async Task InspectorWorksIndependentlyAndChecksIdentity()
    {
        var result = await Fake("'ffprobe version 7.1 full_build'").CheckAsync(Shell, Shell, default);
        Assert.False(result.CanEncodeH264);
        Assert.True(result.CanInspectVideo);
        Assert.Equal("7.1", result.FFprobe.Version);
    }

    [Theory(Timeout = 30000)]
    [InlineData(" V..... libx264 CPU", true)]
    [InlineData(" V..... libx264rgb mentions libx264", false)]
    [InlineData(" A..... libx264", false)]
    public async Task ChecksExactVideoEncoder(string line, bool supported)
    {
        var result = await Fake("'ffmpeg version 6.0'", $"'{line}'").CheckAsync(Shell, "", default);
        Assert.Equal(supported, result.CanEncodeH264);
        Assert.False(result.CanInspectVideo);
        Assert.Equal("6.0", result.FFmpeg.Version);
        if (!supported)
            Assert.Contains("libx264", result.FFmpeg.Problem);
    }

    [Fact(Timeout = 30000)]
    public async Task FailedProbeDoesNotLeakOutputOrBlockOnStderr()
    {
        var result = await Fake(@"[Console]::Error.Write('private' * 50000); 'ffprobe version 5'; exit 3")
            .CheckAsync("", Shell, default);
        Assert.False(result.CanInspectVideo);
        Assert.DoesNotContain("private", result.FFprobe.Problem);
        Assert.Contains("ffprobe.exe", result.FFprobe.Problem);
    }

    [Fact(Timeout = 15000)]
    public async Task TimeoutStopsUnresponsiveTool()
    {
        var result = await Fake("Start-Sleep -Seconds 60", seconds: 1).CheckAsync("", Shell, default);
        Assert.Contains("timed out", result.FFprobe.Problem);
    }

    [Fact]
    public async Task CheckingDraftDoesNotSaveAndEditingClearsResults()
    {
        var store = new LocalSettingsStore(Path.GetTempPath());
        var editor = new SettingsViewModel(store, new VideoToolProbe());
        await editor.CheckToolsAsync();
        Assert.Contains("FFmpeg", editor.ToolMessage);
        Assert.Contains("ffprobe", editor.ToolMessage);
        editor.FFprobePath = Shell;
        Assert.Null(editor.ToolMessage);
        Assert.True(editor.CanCheck);
        Assert.Equal("", store.Current.FFprobePath);
    }

    [Fact]
    public async Task EditedDraftDiscardsLateResults()
    {
        var probe = new DelayedProbe();
        var editor = new SettingsViewModel(new LocalSettingsStore(Path.GetTempPath()), probe);
        var pending = editor.CheckToolsAsync();
        Assert.False(editor.CanCheck);
        editor.FFmpegPath = Shell;
        Assert.True(probe.Token.IsCancellationRequested);
        probe.Completion.SetResult(new(new("1", null), new("1", null)));
        await pending;
        Assert.Null(editor.ToolMessage);
        Assert.True(editor.CanCheck);
    }

    private sealed class DelayedProbe : IVideoToolProbe
    {
        internal readonly TaskCompletionSource<VideoTools> Completion = new();
        internal CancellationToken Token { get; private set; }
        public Task<VideoTools> CheckAsync(string ffmpegPath, string ffprobePath, CancellationToken token)
        {
            Token = token;
            return Completion.Task;
        }
    }
}
