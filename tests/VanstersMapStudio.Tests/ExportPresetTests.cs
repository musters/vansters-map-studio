using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class ExportPresetTests
{
    private static MainWindowViewModel NewTrip()
    {
        var model = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
        Assert.True(model.CreateProject(new() { Name = "Trip", Title = "Lake", Region = "North" }, () => false));
        return model;
    }

    [Theory]
    [InlineData("24", 24, 1, 360)]
    [InlineData("25", 25, 1, 375)]
    [InlineData("30", 30, 1, 450)]
    [InlineData("50", 50, 1, 750)]
    [InlineData("60", 60, 1, 900)]
    [InlineData("30000/1001", 30000, 1001, 450)]
    [InlineData("60000/1001", 60000, 1001, 899)]
    [InlineData(" 49 / 2 ", 49, 2, 368)]
    public void SummaryAndEncoderShareExactRateAndRoundedCount(string rate, int numerator, int denominator, int count)
    {
        using var shell = NewTrip();
        shell.PresetEditor!.Rate = rate;
        shell.ApplyOutput();
        Assert.Null(shell.DurationError);
        var output = shell.Project!.Output;
        Assert.Equal(new FrameSize(1920, 1080), output.Video.Size);
        Assert.Equal(new FrameSize(960, 720), output.Preset.MinimapSize);
        Assert.Equal(numerator, output.Video.RateNumerator);
        Assert.Equal(denominator, output.Video.RateDenominator);
        Assert.Equal(count, output.Video.FrameCount);
        Assert.Equal(count - 1, output.Timing.LastFrameIndex);
        Assert.Equal((decimal)count * denominator / numerator, output.Timing.ActualSeconds);
        Assert.Contains($"0–{count - 1}", shell.DurationSummary);
        Assert.Contains($"{shell.PresetEditor.Rate} fps", shell.DurationSummary);
    }

    [Theory]
    [InlineData(RateMode.Quality, 0)]
    [InlineData(RateMode.Quality, 51)]
    [InlineData(RateMode.Bitrate, 40)]
    public async Task SaveReopenRetainsOnlySelectedModeAndIndependentMinimap(RateMode mode, int value)
    {
        var folder = Directory.CreateTempSubdirectory("Presets");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            using var shell = NewTrip();
            Assert.True(await shell.SaveProjectAsync(path));
            shell.ApplyOutput();
            Assert.False(shell.HasUnsavedProject);
            var previous = shell.Project!.Output;
            var draft = shell.PresetEditor!;
            draft.Resolution = IntroResolution.UHD;
            draft.MinimapWidth = "1052";
            draft.MinimapHeight = "789";
            draft.Rate = "30000/1001";
            draft.Mode = mode;
            draft.Quality = mode == RateMode.Quality ? value.ToString() : "inactive";
            draft.Bitrate = mode == RateMode.Bitrate ? value.ToString() : "inactive";
            shell.ApplyOutput();
            Assert.Null(shell.DurationError);
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(ExportPreset.Default, previous.Preset);
            var updated = shell.Project.Output;
            Assert.Equal(new FrameSize(3840, 2160), updated.Video.Size);
            Assert.Equal(new VideoRateControl(mode, value), updated.Video.Control);
            Assert.Equal(new FrameSize(1052, 789), updated.Preset.MinimapSize);
            Assert.Equal(15.015m, updated.Timing.ActualSeconds);
            draft = shell.PresetEditor!;
            draft.Rate = "60";
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            string json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("inactive", json);
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.Equal(updated.Preset, shell.Project.Output.Preset);
            Assert.Equal(updated.Video, shell.Project.Output.Video);
            Assert.Equal("30000/1001", shell.PresetEditor!.Rate);
            Assert.False(shell.HasUnsavedProject);

            using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            reader.PresetEditor!.Rate = "24";
            reader.ApplyOutput();
            Assert.Equal(updated.Video, reader.Project!.Output.Video);
            Assert.False(reader.HasUnsavedProject);

            var active = shell.Project;
            var doc = JsonNode.Parse(json)!.AsObject();
            string other = Path.Combine(folder.FullName, "Other.vmsproj");
            doc["Preset"]!["RateDenominator"] = 0;
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.False(await shell.OpenProjectAsync(other, () => true));
            Assert.Same(active, shell.Project);
            doc.Remove("Preset");
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.True(await shell.OpenProjectAsync(other, () => false), shell.OpenError);
            Assert.Equal(ExportPreset.Default, shell.Project!.Output.Preset);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            folder.Delete(true);
        }
    }

    [Fact]
    public void InvalidDraftCannotPartiallyChangeDurationOrPreset()
    {
        using var shell = NewTrip();
        var previous = shell.Project!.Output;
        int changes = 0;
        shell.Project.IntroChanged += (_, _) => changes++;
        shell.DurationText = "10";
        foreach (var rate in new[] { "0", "-1", "1/0", "0/1", "24/", "30/1/1", "1/999", "29.97", "2147483647" })
        {
            shell.PresetEditor!.Rate = rate;
            shell.ApplyOutput();
            Assert.NotNull(shell.DurationError);
            Assert.Same(previous, shell.Project.Output);
        }
        var draft = shell.PresetEditor!;
        draft.Rate = "50";
        draft.Quality = "52";
        shell.ApplyOutput();
        Assert.NotNull(shell.DurationError);
        draft.Mode = RateMode.Bitrate;
        draft.Bitrate = "0";
        shell.ApplyOutput();
        Assert.NotNull(shell.DurationError);
        draft.Bitrate = "16";
        foreach (var width in new[] { "0", "-1", "1.2", "2147483647" })
        {
            draft.MinimapWidth = width;
            shell.ApplyOutput();
            Assert.NotNull(shell.DurationError);
            Assert.Same(previous, shell.Project.Output);
        }
        Assert.Equal(0, changes);
        draft.MinimapWidth = "960";
        shell.ApplyOutput();
        Assert.Null(shell.DurationError);
        Assert.Equal(1, changes);
        Assert.Equal(500, shell.Project.Intro.FrameCount);
        Assert.Throws<ArgumentException>(() => new VideoRateControl((RateMode)55, 10));
        Assert.Throws<ArgumentException>(() => new ExportPreset((IntroResolution)55, 30, 1, 1, 1, previous.Preset.Control));
    }

    [Fact]
    public void DurationAndRateAreAppliedTogetherEvenWhenTheNewDurationCannotUseTheOldRate()
    {
        using var shell = NewTrip();
        shell.DurationText = 0.01m.ToString(CultureInfo.CurrentCulture);
        shell.PresetEditor!.Rate = "60";
        shell.ApplyOutput();
        Assert.Null(shell.DurationError);
        Assert.Equal(1, shell.Project!.Intro.FrameCount);
        var output = shell.Project.Output;
        shell.PresetEditor!.Rate = "30";
        shell.ApplyOutput();
        Assert.NotNull(shell.DurationError);
        Assert.Same(output, shell.Project.Output);
    }
}
