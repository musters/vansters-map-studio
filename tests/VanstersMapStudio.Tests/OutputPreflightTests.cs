using System;
using System.IO;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Export;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class OutputPreflightTests
{
    private static readonly ResourceLimits Limits = new(new());
    private static readonly ProjectOutput Uhd = new(15, new(IntroResolution.UHD, 30, 1, 960, 720,
        new(RateMode.Bitrate, 40)));

    [Fact]
    public void UhdVideoSequenceAndSingleFrameHaveDifferentDiskCosts()
    {
        var size = Uhd.Preset.IntroSize;
        var video = new OutputPreflight(Uhd, OutputKind.Video, size, Limits, default);
        Assert.Equal(450, video.FrameCount);
        Assert.Equal(15360, size.Stride);
        Assert.Equal(33_177_600, video.FrameBytes);
        Assert.Equal(31.6, Math.Round(video.FrameBytes / (double)ResourceLimits.BytesPerMiB, 1));
        Assert.Equal(FrameStream.BufferCount, video.Buffers);
        Assert.Equal(5 * video.FrameBytes, video.WorkingBytes);
        Assert.Equal(75m, video.VideoMB);
        Assert.Null(video.PngPlanningBytes);
        var sequence = new OutputPreflight(Uhd, OutputKind.PngSequence, size, Limits, default);
        Assert.Equal(14_929_920_000L, sequence.PngPlanningBytes);
        Assert.Null(sequence.VideoMB);
        Assert.NotEmpty(sequence.Warnings);
        Assert.Equal(video.WorkingBytes, sequence.WorkingBytes);
        var still = new OutputPreflight(Uhd, OutputKind.IntroPng, size, Limits, default);
        Assert.Null(still.Timing);
        Assert.Equal(1, still.FrameCount);
        Assert.Equal(video.FrameBytes, still.PngPlanningBytes);
        Assert.Equal(1, still.Buffers);
        Assert.Equal(video.FrameBytes * 4, still.WorkingBytes);
    }

    [Fact]
    public void UsesPlaybackDurationForRationalFpsAndNeverInventsQualitySize()
    {
        var output = new ProjectOutput(15m, new(IntroResolution.HD, 30000, 1001, 960, 720, Uhd.Preset.Control));
        var report = new OutputPreflight(output, OutputKind.Video, output.Preset.IntroSize, Limits, default);
        Assert.Same(output.Timing, report.Timing);
        Assert.Equal(output.Video.FrameCount, report.FrameCount);
        Assert.Equal(15.015m, report.Timing!.ActualSeconds);
        Assert.Equal(75.075m, report.VideoMB);
        var quality = new ProjectOutput(15m, ExportPreset.Default);
        var uncertain = new OutputPreflight(quality, OutputKind.Video, quality.Preset.IntroSize, Limits, new(null, 1));
        Assert.Null(uncertain.VideoMB);
        Assert.NotEmpty(uncertain.Warnings);
        var model = new OutputCheckViewModel(quality, Limits, null, null);
        Assert.Contains("uncertain", model.Summary);
        Assert.Contains("Unknown", model.Resources);
        Assert.False(model.UseSize());
    }

    [Fact]
    public void RejectsInvalidDimensionsAndChecksConfiguredLimitsBeforeAllocating()
    {
        void Check(FrameSize size, AppSettings settings) =>
            Assert.Throws<InvalidDataException>(() => new OutputPreflight(Uhd, OutputKind.MinimapPng, size,
                new(settings), default));
        Check(default, new());
        Check(new(960, 720), new(RasterWidth: 959));
        Check(new(960, 720), new(RasterHeight: 719));
        Check(new(960, 720), new(RasterPixels: 691199));
        Check(new(960, 720), new(DecodedImageMiB: 2));
        Check(new(32768, 16384), new(RasterWidth: 32768, RasterPixels: 600_000_000, DecodedImageMiB: 4096));
        Assert.Throws<InvalidDataException>(() =>
            new OutputPreflight(Uhd, OutputKind.Video, new(1, 1), Limits, default));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new OutputPreflight(Uhd, OutputKind.MinimapPng, new(1, 1), Limits, default, 0));
    }

    [Fact]
    public void CapacityThresholdsAreInclusiveAndIndependent()
    {
        var size = Uhd.Preset.IntroSize;
        long memory = size.ByteCount * 10L;
        const long disk = 93_750_000;
        Assert.Empty(new OutputPreflight(Uhd, OutputKind.Video, size, Limits, new(memory + 1, disk + 1)).Warnings);
        Assert.Equal(2, new OutputPreflight(Uhd, OutputKind.Video, size, Limits, new(memory, disk)).Warnings.Length);
        var large = new OutputPreflight(Uhd, OutputKind.MinimapPng, new(4096, 4096), Limits, default);
        Assert.Single(large.Warnings);
        var longJob = new ProjectOutput(60, ExportPreset.Default);
        Assert.Single(new OutputPreflight(longJob, OutputKind.Video, longJob.Preset.IntroSize, Limits, default).Warnings);
    }

    [Fact]
    public async Task HardBlocksAndDeclinedWarningsStopBeforeAssetAccessOrGeneration()
    {
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46)]]
        };
        project.SetOutput(15, Uhd.Preset);
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Task<bool> Run(ResourceLimits limits, Func<OutputPreflight, bool>? confirm = null) =>
            ExportSnapshot.RunAsync(project, missing, limits, null, _ => throw new Exception(),
                (_, _) => throw new Exception(), kind: OutputKind.PngSequence, confirmLarge: confirm);
        await Assert.ThrowsAsync<InvalidDataException>(() => Run(new(new(RasterWidth: 1000))));
        await Assert.ThrowsAsync<ResourceCapacityException>(() => Run(Limits));
        Assert.False(await Run(Limits, report =>
        {
            Assert.Equal(450, report.FrameCount);
            return false;
        }));
        Assert.True(await ExportSnapshot.RunAsync(project, Path.GetTempPath(), Limits, null,
            _ => throw new Exception(), (job, _) =>
            {
                Assert.Equal(OutputKind.PngSequence, job.Preflight.Kind);
                Assert.Equal(2, job.Preflight.Buffers);
                Assert.Equal(5L * job.Size.ByteCount, job.Preflight.WorkingBytes);
                Assert.Equal(project.Output.Video.FrameCount, job.Preflight.FrameCount);
                job.RenderPng(0, new byte[job.Size.ByteCount]);
                return Task.CompletedTask;
            }, kind: OutputKind.PngSequence, confirmLarge: _ => true, buffers: 2));
    }

    [Fact]
    public async Task ResizingTransfersOnlyDimensionsToTheDraftAndChecksLocalCapacity()
    {
        using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(shell.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "North" }, () => false));
        var original = shell.Project!.Output;
        shell.PresetEditor!.Rate = "24";
        var model = shell.CreateOutputCheck();
        model.Resolution = IntroResolution.UHD;
        Assert.Equal(IntroResolution.HD, shell.PresetEditor.Resolution);
        Assert.True(model.UseSize());
        Assert.Equal(IntroResolution.UHD, shell.PresetEditor.Resolution);
        Assert.Equal("24", shell.PresetEditor.Rate);
        Assert.Same(original, shell.Project.Output);
        model.Kind = OutputKind.MinimapPng;
        model.Width = "0";
        Assert.False(model.UseSize());
        Assert.Null(model.Estimate);
        model.Width = "1052";
        model.Height = "789";
        await model.RefreshAsync(Path.GetTempPath());
        Assert.True(model.Estimate!.Capacity.AvailableMemory > 0);
        Assert.True(model.Estimate.Capacity.AvailableDisk > 0);
        Assert.Null(AvailableResources.DiskBytes(null));
        Assert.True(model.UseSize());
        Assert.Equal("1052", shell.PresetEditor.MinimapWidth);
        Assert.Same(original, shell.Project.Output);
        shell.ApplyOutput();
        Assert.Equal(new FrameSize(1052, 789), shell.Project.Output.Preset.MinimapSize);
    }
}
