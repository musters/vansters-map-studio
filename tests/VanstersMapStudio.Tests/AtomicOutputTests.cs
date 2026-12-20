using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Export;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class AtomicOutputTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("Publish ");
    private string Media => Path.Combine(_folder.FullName, "lake.png");
    private string Text => Media + ".credits.txt";
    private string Json => Media + ".credits.json";
    private string Manifest => Media + ".manifest.json";
    private const string Frame = "frame0001.png";
    private static readonly AttributionManifest Credits = AttributionManifest.Review(
        new AdventureProject("Lake", AdventureActivity.Hiking, "Trip", "North"),
        new AssetCheck([], []), _ => throw new InvalidOperationException())!;

    public void Dispose() => _folder.Delete(true);

    private void Existing(bool sequence = false)
    {
        if (sequence) Directory.CreateDirectory(Media);
        File.WriteAllText(sequence ? Path.Combine(Media, Frame) : Media, "old");
        File.WriteAllText(Text, "old text");
        File.WriteAllText(Json, "old json");
        File.WriteAllText(Manifest, "old manifest");
    }

    private void Preserved(bool sequence = false)
    {
        Assert.Equal("old", File.ReadAllText(sequence ? Path.Combine(Media, Frame) : Media));
        Assert.Equal("old text", File.ReadAllText(Text));
        Assert.Equal("old json", File.ReadAllText(Json));
        Assert.Equal("old manifest", File.ReadAllText(Manifest));
        Assert.Equal(4, _folder.GetFileSystemInfos().Length);
    }

    private Task<Publication> Publish(bool sequence = false, AtomicOutput? publisher = null,
        Func<OverwriteRequest, bool>? approve = null, Action<string>? validate = null,
        CancellationToken token = default) =>
        (publisher ?? new()).PublishAsync(Media, sequence ? OutputKind.PngSequence : OutputKind.IntroPng, Credits,
            async (path, stop) =>
            {
                await File.WriteAllTextAsync(sequence ? Path.Combine(path, Frame) : path, "new", stop);
                await File.WriteAllTextAsync(path + ".manifest.json", "new manifest", stop);
            },
            (path, _) =>
            {
                Assert.Equal(_folder.FullName, Directory.GetParent(path)!.Parent!.Parent!.FullName);
                Assert.Equal("new", File.ReadAllText(sequence ? Path.Combine(path, Frame) : path));
                Assert.Contains("Source credits", File.ReadAllText(path + ".credits.txt"));
                Assert.Contains("Sources", File.ReadAllText(path + ".credits.json"));
                validate?.Invoke(path);
                return Task.CompletedTask;
            }, (request, _) => Task.FromResult(approve?.Invoke(request) ?? true), token);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacesOnlyAfterValidationAndApproval(bool sequence)
    {
        Existing(sequence);
        bool validated = false, asked = false;
        var result = await Publish(sequence, approve: request =>
        {
            Assert.True(validated);
            Assert.Equal(sequence, request.IncludesSequence);
            Assert.Equal(4, request.Names.Count);
            Assert.Equal("old text", File.ReadAllText(Text));
            asked = true;
            return true;
        }, validate: _ => validated = true);
        Assert.True(asked);
        Assert.True(result.Committed);
        Assert.Null(result.RetainedFolder);
        Assert.Equal("new", File.ReadAllText(sequence ? Path.Combine(Media, Frame) : Media));
        Assert.Contains("Source credits", File.ReadAllText(Text));
        Assert.Contains("Sources", File.ReadAllText(Json));
        Assert.Equal("new manifest", File.ReadAllText(Manifest));
        Assert.Equal(4, _folder.GetFileSystemInfos().Length);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task MidCommitFailureReversesReplacements(bool sequence, int fail)
    {
        Existing(sequence);
        var publisher = new AtomicOutput(index =>
        {
            if (index == fail) throw new IOException("Interrupted");
        });
        var error = await Assert.ThrowsAsync<IOException>(() => Publish(sequence, publisher));
        Assert.Equal("Interrupted", error.Message);
        Preserved(sequence);
    }

    [Fact]
    public async Task FailedFirstPublicationRemovesNewSidecars()
    {
        var publisher = new AtomicOutput(index =>
        {
            if (index == 3) throw new IOException("Interrupted");
        });
        await Assert.ThrowsAsync<IOException>(() => Publish(publisher: publisher,
            approve: _ => throw new InvalidOperationException()));
        Assert.Empty(_folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task RejectionInvalidOutputAndCancellationLeaveAllTargetsAlone()
    {
        Existing();
        Assert.False((await Publish(approve: _ => false)).Committed);
        Preserved();
        await Assert.ThrowsAsync<InvalidDataException>(() => Publish(validate: _ => throw new InvalidDataException()));
        Preserved();
        await Assert.ThrowsAsync<IOException>(() => Publish(validate: path => File.WriteAllText(path, "bad")));
        Preserved();
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Publish(approve: _ =>
        {
            cancel.Cancel();
            return true;
        }, token: cancel.Token));
        Preserved();
    }

    [Fact]
    public async Task ManifestAloneRequiresPermissionAndIsProtectedAgainstChanges()
    {
        File.WriteAllText(Manifest, "existing");
        Assert.False((await Publish(approve: request =>
        {
            Assert.Equal(Path.GetFileName(Manifest), Assert.Single(request.Names));
            return false;
        })).Committed);
        await Assert.ThrowsAsync<IOException>(() =>
            Publish(validate: stage => File.WriteAllText(stage + ".manifest.json", "changed")));
        Assert.Equal("existing", File.ReadAllText(Manifest));
        Assert.Single(_folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task ExistingSidecarAloneRequiresApprovalAndExternalEditsSurvive()
    {
        File.WriteAllText(Text, "old");
        await Assert.ThrowsAsync<IOException>(() => Publish(approve: request =>
        {
            Assert.Equal(Path.GetFileName(Text), Assert.Single(request.Names));
            File.WriteAllText(Text, "new");
            return true;
        }));
        Assert.Equal("new", File.ReadAllText(Text));
        Assert.Single(_folder.GetFiles());
    }

    [Fact]
    public async Task InterruptedRollbackPreservesRecoveryFolderAndDoesNotClobberThirdPartyFile()
    {
        Existing(true);
        var publisher = new AtomicOutput(index =>
        {
            if (index != 3) return;
            File.WriteAllText(Media, "concurrent");
        });
        var error = await Assert.ThrowsAsync<OutputRecoveryException>(() => Publish(true, publisher));
        Assert.Equal("concurrent", File.ReadAllText(Media));
        Assert.Equal("old", File.ReadAllText(Path.Combine(error.RecoveryFolder, "previous", "lake.png", Frame)));
        Assert.Equal("old text", File.ReadAllText(Text));
        Assert.Equal("old json", File.ReadAllText(Json));
        Assert.Equal("old manifest", File.ReadAllText(Manifest));
    }

    [Fact]
    public async Task RefusesMixedSequenceDirectory()
    {
        Existing(true);
        string project = Path.Combine(Media, "trip.vmsproj");
        File.WriteAllText(project, "keep");
        await Assert.ThrowsAsync<IOException>(() => Publish(true));
        Assert.Equal("keep", File.ReadAllText(project));
        Preserved(true);
    }

    [Fact]
    public async Task ConcurrentJobCannotPublishToReservedDestination()
    {
        Task<Publication>? other = null;
        var result = await Publish(validate: _ => other = Publish());
        Assert.True(result.Committed);
        await Assert.ThrowsAsync<IOException>(() => other!);
    }

    [Fact]
    public async Task LateExternalEditIsRestoredWithTheOriginalCredits()
    {
        Existing();
        var publisher = new AtomicOutput(index =>
        {
            if (index == 3) File.WriteAllText(Media, "changed after review");
        });
        await Assert.ThrowsAsync<IOException>(() => Publish(publisher: publisher));
        Assert.Equal("changed after review", File.ReadAllText(Media));
        Assert.Equal("old text", File.ReadAllText(Text));
        Assert.Equal("old json", File.ReadAllText(Json));
        Assert.Equal("old manifest", File.ReadAllText(Manifest));
        Assert.Equal(4, _folder.GetFileSystemInfos().Length);
    }

    [Fact]
    public async Task LockedMediaRollsBackAlreadyReplacedCredits()
    {
        Existing();
        using var locked = File.OpenRead(Media);
        await Assert.ThrowsAnyAsync<IOException>(() => Publish());
        Preserved();
    }

    [Fact]
    public async Task WriterFailureAndUnexpectedSidecarCannotPublish()
    {
        Existing();
        await Assert.ThrowsAsync<IOException>(() => new AtomicOutput().PublishAsync(Media, OutputKind.IntroPng,
            Credits, async (path, token) =>
            {
                await File.WriteAllTextAsync(path, "partial", token);
                throw new IOException("Write failed");
            }, (_, _) => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException()));
        Preserved();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Publish(validate: path => File.WriteAllText(path + ".extra", "unexpected")));
        Preserved();
    }

    [Fact]
    public async Task LateCancellationDoesNotSplitTheSet()
    {
        Existing();
        using var cancel = new CancellationTokenSource();
        var publisher = new AtomicOutput(index =>
        {
            if (index == 1) cancel.Cancel();
        });
        Assert.True((await Publish(publisher: publisher, token: cancel.Token)).Committed);
        Assert.Equal("new", File.ReadAllText(Media));
        Assert.Contains("Source credits", File.ReadAllText(Text));
        Assert.Contains("Sources", File.ReadAllText(Json));
        Assert.Equal("new manifest", File.ReadAllText(Manifest));
        Assert.Equal(4, _folder.GetFileSystemInfos().Length);
    }

    [Theory]
    [InlineData("trip.vmsproj")]
    [InlineData("Assets/route.png")]
    [InlineData("movie.mp4")]
    public async Task RejectsProtectedAndMismatchedPngDestinations(string name)
    {
        _folder.CreateSubdirectory("Assets");
        bool started = false;
        var failure = await Record.ExceptionAsync(() => new AtomicOutput().PublishAsync(
            Path.Combine(_folder.FullName, name), OutputKind.IntroPng, Credits, (_, _) =>
            {
                started = true;
                return Task.CompletedTask;
            }, (_, _) => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException()));
        Assert.True(failure is IOException or ArgumentException);
        Assert.False(started);
        Assert.Single(_folder.GetFileSystemInfos());
    }

    [Fact]
    public async Task SnapshotDeclineReturnsFalseAndStopsProgress()
    {
        Existing();
        var progress = new ExportProgress();
        var project = new AdventureProject("Loop", AdventureActivity.Hiking, "Trip", "North")
        {
            RouteSegments = [[new(-75.004, 46), new(-75, 46.001), new(-74.996, 46)]]
        };
        Assert.False(await ExportSnapshot.RunAsync(project, _folder.FullName, new ResourceLimits(new()), null,
            _ => throw new InvalidOperationException(), (job, _) => job.PublishAsync(Media,
                (path, _) =>
                {
                    var pixels = new byte[job.Size.ByteCount];
                    job.RenderPng(0, pixels);
                    OutputValidationTests.Save(path, job.Size, pixels);
                    return Task.CompletedTask;
                }, (_, _) => Task.FromResult(false)), kind: OutputKind.IntroPng, confirmLarge: _ => true,
            progress: progress));
        Assert.Equal(ExportStage.Stopped, progress.Read().Stage);
        Preserved();
    }
}
