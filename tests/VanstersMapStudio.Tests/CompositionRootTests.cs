using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using Xunit;

namespace VanstersMapStudio.Tests;

public class CompositionRootTests
{
    [Fact]
    public void DefaultShellDoesNotAdvertiseUnimplementedFeatures()
    {
        var defaults = CompositionRoot.CreateDefault();
        Assert.IsType<Direct2DFrameRenderer>(defaults.FrameRenderer);
        var shell = defaults.CreateMainWindowViewModel();

        Assert.True(shell.CanOpenProjects);
        Assert.True(shell.CanRenderPreview);
        Assert.False(shell.CanOpenMap);
        Assert.False(shell.CanExport);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void EachServiceCanBeReplacedIndependently(bool open, bool render, bool export)
    {
        var root = new CompositionRoot(new Storage(open), new Preview(render), new Exporter(export),
            new TestLog(), new TestSettings(), new TestRenderer());
        var shell = root.CreateMainWindowViewModel();

        Assert.Equal(open, shell.CanOpenProjects);
        Assert.Equal(render, shell.CanRenderPreview);
        Assert.Equal(export, shell.CanExport);
    }

    [Fact]
    public void WindowsShareServicesOnlyWithinTheirOwnComposition()
    {
        var storage = new Storage(false);
        var root = new CompositionRoot(storage, new Preview(false), new Exporter(false),
            new TestLog(), new TestSettings(), new TestRenderer());
        var first = root.CreateMainWindowViewModel();
        var second = root.CreateMainWindowViewModel();
        var other = new CompositionRoot(new Storage(false), new Preview(false), new Exporter(false),
            new TestLog(), new TestSettings(), new TestRenderer()).CreateMainWindowViewModel();

        Assert.NotSame(first, second);
        Assert.False(first.CanOpenProjects);
        storage.CanOpenProjects = true;
        Assert.True(first.CanOpenProjects);
        Assert.True(second.CanOpenProjects);
        Assert.False(other.CanOpenProjects);
    }

    private sealed class TestRenderer : IFrameRenderer
    {
        public TextMeasurement Measure(string text, ThemeFont font, CancellationToken token = default) =>
            throw new System.NotSupportedException();

        public FontManifest Render(FrameScene scene, FrameCamera camera, FrameSize size, FrameState state,
            System.Span<byte> destination, CancellationToken cancellationToken = default) =>
            throw new System.InvalidOperationException("Creating a view model must not render frames.");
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
        public System.IDisposable? TryAcquireWriter(string path) => throw new System.NotSupportedException();
        public Task<OpenedProject> OpenAsync(string path, ResourceLimits limits, CancellationToken token = default) =>
            throw new System.InvalidOperationException("Creating a view model must not open projects.");
        public Task<SavedProjectFile> RecoverAsync(string pendingPath, ResourceLimits limits, CancellationToken token = default) =>
            throw new System.InvalidOperationException("Creating a view model must not recover projects.");
        public Task<SavedProjectFile> SaveAsync(AdventureProject project, string destination, ResourceLimits limits,
            SavedProjectFile? previous = null, CancellationToken token = default) =>
            throw new System.InvalidOperationException("Creating a view model must not save projects.");
    }

    private sealed record Preview(bool CanRenderPreview) : IPreviewService;
    private sealed record Exporter(bool CanExport) : IExportService;
}
