using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public sealed record SavedProjectFile(string Path, string Sha256);

public interface IProjectStorage
{
    bool CanOpenProjects { get; }
    Task<SavedProjectFile> RecoverAsync(string pendingPath, ResourceLimits limits, CancellationToken token = default);
    Task<SavedProjectFile> SaveAsync(AdventureProject project, string destination, ResourceLimits limits,
        SavedProjectFile? previous = null, CancellationToken token = default);
}

public interface IPreviewService
{
    bool CanRenderPreview { get; }
}

public interface IExportService
{
    bool CanExport { get; }
}
