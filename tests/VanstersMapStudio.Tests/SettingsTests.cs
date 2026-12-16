using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.ViewModels;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("VmsSettings-");
    private string Folder => Path.Combine(_temp.FullName, "preferences");
    private string FilePath => Path.Combine(Folder, "settings.json");

    [Fact]
    public async Task PreferencesRoundTripAfterRestartAndCancelDiscardsDraft()
    {
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        Assert.Null(store.Warning);
        Assert.False(Directory.Exists(Folder));
        var draft = new SettingsViewModel(store, new Export.VideoToolProbe())
        {
            FFmpegPath = @"C:\Tools\ffmpeg.exe",
            FFprobePath = @"C:\Tools\ffprobe.exe",
            DecodedImageMiB = "1024",
            CacheMiB = "128"
        };
        Assert.Equal(new AppSettings(), store.Current);
        Assert.True(await draft.SaveAsync(_ => true));
        var expected = new AppSettings(draft.FFmpegPath, draft.FFprobePath, 1024, 128);
        Assert.Equal(expected, store.Current);
        var discarded = new SettingsViewModel(store, new Export.VideoToolProbe()) { CacheMiB = "32" };
        Assert.NotEqual(discarded.CacheMiB, new SettingsViewModel(store, new Export.VideoToolProbe()).CacheMiB);

        var restarted = new LocalSettingsStore(Folder);
        await restarted.LoadAsync();
        Assert.Equal(expected, restarted.Current);
        Assert.Null(restarted.Warning);
        await restarted.SaveAsync(expected with { CacheMiB = 64 });
        await store.LoadAsync();
        Assert.Equal(64, store.Current.CacheMiB);
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("{}")]
    [InlineData("{\"Version\":1,\"Settings\":{\"CacheMiB\":-1}}")]
    [InlineData("{\"Version\":1,\"Settings\":null}")]
    public async Task InvalidSettingsWarnAndAreBackedUpOnlyOnSave(string content)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, content);
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        Assert.NotNull(store.Warning);
        Assert.Equal(new AppSettings(), store.Current);
        Assert.Equal(content, File.ReadAllText(FilePath));
        await store.SaveAsync(new AppSettings(CacheMiB: 42));
        Assert.Null(store.Warning);
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(Folder, "*.bak"))));
    }

    [Fact]
    public async Task UnknownSchemaCannotBeOverwritten()
    {
        const string future = """{"Version":3,"NewField":true}""";
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, future);
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        Assert.False(store.CanSave);
        Assert.NotNull(store.Warning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(new()));
        Assert.Equal(future, File.ReadAllText(FilePath));
    }

    [Theory]
    [InlineData("relative.exe", "42")]
    [InlineData(@"C:\Tools\program.txt", "42")]
    [InlineData("", "0")]
    [InlineData("", "12.5")]
    [InlineData("", "99999999999999")]
    public async Task InvalidDraftDoesNotWrite(string path, string budget)
    {
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        var draft = new SettingsViewModel(store, new Export.VideoToolProbe()) { FFmpegPath = path, CacheMiB = budget };
        Assert.False(await draft.SaveAsync(_ => true));
        Assert.NotNull(draft.Message);
        Assert.Equal(new AppSettings(), store.Current);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task LockedDestinationPreservesLiveAndSavedSettingsAndRemovesStagingFile()
    {
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        await store.SaveAsync(new AppSettings(CacheMiB: 48));
        var before = File.ReadAllBytes(FilePath);
        var draft = new SettingsViewModel(store, new Export.VideoToolProbe()) { CacheMiB = "96" };
        using (File.OpenRead(FilePath))
            Assert.False(await draft.SaveAsync(_ => true));
        Assert.NotNull(draft.Message);
        Assert.Equal(48, store.Current.CacheMiB);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
        Assert.True(await draft.SaveAsync(_ => true));
        Assert.Equal(96, store.Current.CacheMiB);
    }

    [Fact]
    public async Task CancelledSavePreservesState()
    {
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync(new AppSettings(CacheMiB: 64), new CancellationToken(true)));
        Assert.Equal(new AppSettings(), store.Current);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task SecondInstanceCannotOverwriteChangesSinceLoad()
    {
        var first = new LocalSettingsStore(Folder);
        var second = new LocalSettingsStore(Folder);
        await first.LoadAsync();
        await second.LoadAsync();
        await first.SaveAsync(new AppSettings(CacheMiB: 321));
        var draft = new SettingsViewModel(second, new Export.VideoToolProbe()) { CacheMiB = "432" };
        Assert.False(await draft.SaveAsync(_ => true));
        Assert.Contains("restart", draft.Message);
        Assert.Equal(new AppSettings(), second.Current);
        await second.LoadAsync();
        Assert.Equal(first.Current, second.Current);
    }

    [Fact]
    public async Task VersionOneRetainsPreferencesAndAddsDefaultsUntilNextSave()
    {
        Directory.CreateDirectory(Folder);
        const string original = """{"Version":1,"Settings":{"DecodedImageMiB":128,"CacheMiB":64}}""";
        File.WriteAllText(FilePath, original);
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        Assert.Equal(new AppSettings(DecodedImageMiB: 128, CacheMiB: 64), store.Current);
        Assert.Equal(original, File.ReadAllText(FilePath));

        var draft = new SettingsViewModel(store, new Export.VideoToolProbe())
        {
            ProjectMiB = "8", GpxMiB = "32", SampleCount = "100000", RasterMiB = "128",
            RasterWidth = "4096", RasterHeight = "8192", RasterPixels = "30000000"
        };
        Assert.True(await draft.SaveAsync());
        var restart = new LocalSettingsStore(Folder);
        await restart.LoadAsync();
        Assert.Equal(new AppSettings("", "", 128, 64, 8, 32, 100000, 128, 4096, 8192, 30000000), restart.Current);
    }

    [Fact]
    public async Task RejectingIncreaseLeavesWorkingSettingsAndFileUntouched()
    {
        var store = new LocalSettingsStore(Folder);
        await store.LoadAsync();
        var draft = new SettingsViewModel(store, new Export.VideoToolProbe()) { RasterWidth = "20000" };
        bool warned = false;
        Assert.False(await draft.SaveAsync(_ => { warned = true; return false; }));
        Assert.True(warned);
        Assert.Equal(new AppSettings(), store.Current);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task OverCapacitySettingsCannotBypassValidationOnDiskOrDuringSave()
    {
        Directory.CreateDirectory(Folder);
        const string oversized = """{"Version":2,"Settings":{"CacheMiB":4096}}""";
        File.WriteAllText(FilePath, oversized);
        var store = new LocalSettingsStore(Folder, () => 4096 * ResourceLimits.BytesPerMiB);
        await store.LoadAsync();
        Assert.Contains("memory", store.Warning);
        Assert.Equal(new AppSettings(), store.Current);
        await Assert.ThrowsAsync<ResourceCapacityException>(() =>
            store.SaveAsync(new AppSettings(CacheMiB: 4096)));
        Assert.Equal(oversized, File.ReadAllText(FilePath));
        Assert.Equal(new AppSettings(), store.Current);
    }

    public void Dispose() => _temp.Delete(recursive: true);
}
