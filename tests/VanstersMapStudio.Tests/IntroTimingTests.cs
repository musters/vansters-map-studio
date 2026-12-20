using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class IntroTimingTests
{
    private static NewProjectViewModel Draft() => new() { Name = "Trip", Title = "Lake", Region = "North" };

    [Fact]
    public void DefaultIsExactlyFourHundredAndFiftyFrames()
    {
        var intro = new AdventureProject("Trip", AdventureActivity.Hiking, "Lake", "North").Intro;
        Assert.Equal(15m, intro.Seconds);
        Assert.Equal(30, intro.RateNumerator);
        Assert.Equal(1, intro.RateDenominator);
        Assert.Equal(450, intro.FrameCount);
        Assert.Equal(449, intro.LastFrameIndex);
        Assert.Equal(15m, intro.ActualSeconds);
    }

    [Theory]
    [InlineData("10", 30, 1, 300)]
    [InlineData("12.5", 24, 1, 300)]
    [InlineData("10.049", 30, 1, 301)]
    [InlineData("10.05", 30, 1, 302)]
    [InlineData("10.15", 30, 1, 305)]
    [InlineData("15", 30000, 1001, 450)]
    [InlineData("10", 60000, 1001, 599)]
    [InlineData("0.017", 30, 1, 1)]
    [InlineData("2147483647", 1, 1, int.MaxValue)]
    public void RoundsOnceToNearestFrameWithHalfUp(string seconds, int numerator, int denominator, int expected)
    {
        var timing = new IntroTiming(decimal.Parse(seconds, CultureInfo.InvariantCulture), numerator, denominator);
        Assert.Equal(expected, timing.FrameCount);
        Assert.Equal(expected - 1, timing.LastFrameIndex);
        Assert.Equal((decimal)expected * denominator / numerator, timing.ActualSeconds);
    }

    [Fact]
    public void FrameStartsUseTheUnroundedRationalRateAndExcludeTheEndBoundary()
    {
        var timing = new IntroTiming(15, 30000, 1001);
        Assert.Equal(0m, timing.FrameStartSeconds(0));
        Assert.Equal(7.5075m, timing.FrameStartSeconds(225));
        Assert.Equal(449m * 1001 / 30000, timing.FrameStartSeconds(timing.LastFrameIndex));
        Assert.True(timing.FrameStartSeconds(timing.LastFrameIndex) < timing.ActualSeconds);
        Assert.Throws<ArgumentOutOfRangeException>(() => timing.FrameStartSeconds(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => timing.FrameStartSeconds(timing.FrameCount));
        var longClip = new IntroTiming(3000000000m, 1, 2);
        Assert.Equal(2999999998m, longClip.FrameStartSeconds(longClip.LastFrameIndex));
    }

    [Fact]
    public void RejectsNonpositiveRatesAndUnrepresentableDurations()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IntroTiming(15, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IntroTiming(15, 30, -1));
        foreach (decimal seconds in new[] { -1m, 0m, 0.016m, 12.0001m, 100000000m, decimal.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>(() => new IntroTiming(seconds));
    }

    [Fact]
    public async Task OnlyAppliedDurationsPersistAndReadOnlyAndInvalidEditsLeaveProjectIntact()
    {
        var folder = Directory.CreateTempSubdirectory("IntroTiming");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            string path = Path.Combine(folder.FullName, "Trip.vmsproj");
            using var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(shell.CreateProject(Draft(), () => false));
            Assert.True(shell.DurationEditable);
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            var original = shell.Project!.Intro;
            foreach (var invalid in new[] { "", "zero", "-1", "0", "0,001", "12,0001", "10.5", "1e1", "999999999",
                "10,00000000000000000000000000000000000000001" })
            {
                shell.DurationText = invalid;
                shell.ApplyOutput();
                Assert.NotNull(shell.DurationError);
                Assert.Same(original, shell.Project.Intro);
                Assert.False(shell.HasUnsavedProject);
            }
            shell.DurationText = "15,0";
            shell.ApplyOutput();
            Assert.Null(shell.DurationError);
            Assert.False(shell.HasUnsavedProject);
            shell.DurationText = "10,05";
            shell.ApplyOutput();
            Assert.True(shell.HasUnsavedProject);
            Assert.Equal(302, shell.Project.Intro.FrameCount);
            Assert.Contains("10,066667", shell.DurationSummary);
            shell.DurationText = "12";
            Assert.True(await shell.SaveProjectAsync(path), shell.SaveStatus);
            string json = await File.ReadAllTextAsync(path);
            Assert.Contains("10.05", json);
            var previous = shell.Project;
            Assert.True(await shell.OpenProjectAsync(path, () => false), shell.OpenError);
            Assert.Equal("10,05", shell.DurationText);
            Assert.Equal(302, shell.Project.Intro.FrameCount);
            previous.SetIntroDuration(14);
            Assert.False(shell.HasUnsavedProject);
            Assert.Equal("10,05", shell.DurationText);

            using var reader = CompositionRoot.CreateDefault().CreateMainWindowViewModel();
            Assert.True(await reader.OpenProjectAsync(path, () => false, confirmReadOnly: () => true));
            Assert.False(reader.DurationEditable);
            reader.DurationText = "12";
            reader.ApplyOutput();
            Assert.Equal(10.05m, reader.Project!.Intro.Seconds);
            Assert.False(reader.HasUnsavedProject);

            var active = shell.Project;
            var doc = JsonNode.Parse(json)!.AsObject();
            var other = Path.Combine(folder.FullName, "Other.vmsproj");
            doc["IntroSeconds"] = 0;
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.False(await shell.OpenProjectAsync(other, () => true));
            Assert.Same(active, shell.Project);
            doc.Remove("IntroSeconds");
            await File.WriteAllTextAsync(other, doc.ToJsonString());
            Assert.True(await shell.OpenProjectAsync(other, () => false), shell.OpenError);
            Assert.Equal(15m, shell.Project!.Intro.Seconds);
            Assert.Equal("15", shell.DurationText);
            Assert.False(shell.HasUnsavedProject);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            folder.Delete(true);
        }
    }

    [Fact]
    public void HalfFrameRoundingDefinesBothEndsOfTheFrameCountRange()
    {
        // At 25 fps the midpoint is exactly 20 ms, representable by the duration editor.
        Assert.Throws<ArgumentOutOfRangeException>(() => new IntroTiming(0.019m, 25));
        Assert.Equal(1, new IntroTiming(0.020m, 25).FrameCount);
        const decimal overflow = (int.MaxValue + 0.5m) / 25;
        var last = new IntroTiming(overflow - 0.001m, 25);
        Assert.Equal(int.MaxValue, last.FrameCount);
        Assert.Equal((int.MaxValue - 1) / 25m, last.FrameStartSeconds(last.LastFrameIndex));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IntroTiming(overflow, 25));
    }

}
