namespace VanstersMapStudio.Core;

// Queries are synchronous and side-effect free. Implementations own any background probes.
public interface IProjectStorage
{
    bool CanOpenProjects { get; }
}

public interface IPreviewService
{
    bool CanRenderPreview { get; }
}

public interface IExportService
{
    bool CanExport { get; }
}
