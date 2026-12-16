using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

public sealed class FutureProjectVersionException(int version) : System.IO.IOException(
    $"Project format {version} requires a newer version of Vansters Map Studio. The file was left unchanged.");

public sealed record SavedProjectFile(string Path, string Sha256);

public sealed record OpenedProject(AdventureProject Project, SavedProjectFile File, bool WasMigrated,
    ImmutableArray<AssetIssue> AssetIssues);

public sealed class ProjectConflictException() : System.IO.IOException(
    "Project changed on disk. Your edits remain open. Restore the original file before retrying or reopen to load the newer version.");

public interface IProjectStorage
{
    System.IDisposable? TryAcquireWriter(string path);
    bool CanOpenProjects { get; }
    Task<OpenedProject> OpenAsync(string path, ResourceLimits limits, CancellationToken token = default);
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
