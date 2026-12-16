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
        var draft = new SettingsViewModel(store)
        {
            FFmpegPath = @"C:\Tools\ffmpeg.exe",
            FFprobePath = @"C:\Tools\ffprobe.exe",
            DecodedImageMiB = "1024",
            CacheMiB = "128"
        };
        Assert.Equal(new AppSettings(), store.Current);
        Assert.True(await draft.SaveAsync());
        var expected = new AppSettings(draft.FFmpegPath, draft.FFprobePath, 1024, 128);
        Assert.Equal(expected, store.Current);
        var discarded = new SettingsViewModel(store) { CacheMiB = "32" };
        Assert.NotEqual(discarded.CacheMiB, new SettingsViewModel(store).CacheMiB);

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
        const string future = """{"Version":2,"NewField":true}""";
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
        var draft = new SettingsViewModel(store) { FFmpegPath = path, CacheMiB = budget };
        Assert.False(await draft.SaveAsync());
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
        var draft = new SettingsViewModel(store) { CacheMiB = "96" };
        using (File.OpenRead(FilePath))
            Assert.False(await draft.SaveAsync());
        Assert.NotNull(draft.Message);
        Assert.Equal(48, store.Current.CacheMiB);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
        Assert.True(await draft.SaveAsync());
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
        var draft = new SettingsViewModel(second) { CacheMiB = "432" };
        Assert.False(await draft.SaveAsync());
        Assert.Contains("restart", draft.Message);
        Assert.Equal(new AppSettings(), second.Current);
        await second.LoadAsync();
        Assert.Equal(first.Current, second.Current);
    }

    public void Dispose() => _temp.Delete(recursive: true);
}
