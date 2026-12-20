using System;
using System.IO;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Rendering;
using VanstersMapStudio.Rendering;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio;

// One composition per application. Windows share services, never their view models.
public sealed class CompositionRoot
{
    private readonly IProjectStorage _storage;
    private readonly IPreviewService _preview;
    private readonly IExportService _export;

    private readonly ISettingsStore _settings;
    private readonly IVideoToolProbe _videoTools = new Export.VideoToolProbe();
    public IFrameRenderer FrameRenderer { get; }
    public IDiagnosticLog Diagnostics { get; }

    public CompositionRoot(IProjectStorage storage, IPreviewService preview, IExportService export, IDiagnosticLog diagnostics,
        ISettingsStore settings, IFrameRenderer frameRenderer)
    {
        FrameRenderer = frameRenderer ?? throw new ArgumentNullException(nameof(frameRenderer));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        _export = export ?? throw new ArgumentNullException(nameof(export));
    }

    public static CompositionRoot CreateDefault()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
            throw new InvalidOperationException("Local application data is unavailable.");
        return CreateLocal(Path.Combine(local, "VanstersMapStudio"));
    }

    internal static CompositionRoot CreateLocal(string appFolder)
    {
        var capabilities = new StudioCapabilities();
        return new CompositionRoot(new ProjectStorage(), capabilities, capabilities,
            new LocalDiagnosticLog(Path.Combine(appFolder, "Logs")),
            new LocalSettingsStore(appFolder), new Direct2DFrameRenderer());
    }

    public ExportCoordinator CreateExportCoordinator(EncodePng png) => new(() => _settings.Current, png);

    public MainWindowViewModel CreateMainWindowViewModel() => new(_storage, _preview, _export, _settings, _videoTools, new RecordingImporter(), Diagnostics, FrameRenderer, CreateExportCoordinator(WindowsPng.EncodeAsync));

    // Replace each registration as its implementation becomes available.
    private sealed class StudioCapabilities : IPreviewService, IExportService
    {
        public bool CanRenderPreview => true;
        public bool CanExport => false;
    }
}
