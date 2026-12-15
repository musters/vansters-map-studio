using System;
using VanstersMapStudio.Core;
using VanstersMapStudio.ViewModels;

namespace VanstersMapStudio;

// One composition per application. Windows share services, never their view models.
public sealed class CompositionRoot
{
    private readonly IProjectStorage _storage;
    private readonly IPreviewService _preview;
    private readonly IExportService _export;

    public CompositionRoot(IProjectStorage storage, IPreviewService preview, IExportService export)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        _export = export ?? throw new ArgumentNullException(nameof(export));
    }

    public static CompositionRoot CreateDefault()
    {
        var unavailable = new UnavailableCapabilities();
        return new CompositionRoot(storage: unavailable, preview: unavailable, export: unavailable);
    }

    public MainWindowViewModel CreateMainWindowViewModel() => new(_storage, _preview, _export);

    // Replace each registration as its implementation becomes available.
    private sealed class UnavailableCapabilities : IProjectStorage, IPreviewService, IExportService
    {
        public bool CanOpenProjects => false;
        public bool CanRenderPreview => false;
        public bool CanExport => false;
    }
}
