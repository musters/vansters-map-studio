using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using Xunit;

namespace VanstersMapStudio.Tests;

public class CompositionRootTests
{
    [Fact]
    public void DefaultShellDoesNotAdvertiseUnimplementedFeatures()
    {
        var shell = CompositionRoot.CreateDefault().CreateMainWindowViewModel();

        Assert.False(shell.CanOpenProjects);
        Assert.False(shell.CanRenderPreview);
        Assert.False(shell.CanExport);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void EachServiceCanBeReplacedIndependently(bool open, bool render, bool export)
    {
        var root = new CompositionRoot(new Storage(open), new Preview(render), new Exporter(export), new TestLog(), new TestSettings());
        var shell = root.CreateMainWindowViewModel();

        Assert.Equal(open, shell.CanOpenProjects);
        Assert.Equal(render, shell.CanRenderPreview);
        Assert.Equal(export, shell.CanExport);
    }

    [Fact]
    public void WindowsShareServicesOnlyWithinTheirOwnComposition()
    {
        var storage = new Storage(false);
        var root = new CompositionRoot(storage, new Preview(false), new Exporter(false), new TestLog(), new TestSettings());
        var first = root.CreateMainWindowViewModel();
        var second = root.CreateMainWindowViewModel();
        var other = new CompositionRoot(new Storage(false), new Preview(false), new Exporter(false), new TestLog(), new TestSettings()).CreateMainWindowViewModel();

        Assert.NotSame(first, second);
        Assert.False(first.CanOpenProjects);
        storage.CanOpenProjects = true;
        Assert.True(first.CanOpenProjects);
        Assert.True(second.CanOpenProjects);
        Assert.False(other.CanOpenProjects);
    }

    private sealed class TestSettings : ISettingsStore
    {
        public AppSettings Current { get; } = new();
        public string? Warning => null;
        public bool CanSave => true;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task SaveAsync(AppSettings proposed, CancellationToken token = default) =>
            throw new System.InvalidOperationException();
    }

    private sealed class TestLog : IDiagnosticLog
    {
        public Task<DiagnosticResult> WriteAsync(DiagnosticEvent kind, CancellationToken cancellationToken = default)
            => throw new System.InvalidOperationException("Creating a view model must not write logs.");
    }

    private sealed class Storage(bool available) : IProjectStorage
    {
        public bool CanOpenProjects { get; set; } = available;
    }

    private sealed record Preview(bool CanRenderPreview) : IPreviewService;
    private sealed record Exporter(bool CanExport) : IExportService;
}
