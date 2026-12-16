using System.Threading;
using System.Threading.Tasks;

namespace VanstersMapStudio.Core;

// No free-form text, exceptions or project data cross the logging boundary.
public enum DiagnosticEvent
{
    ApplicationStarted,
    ApplicationStopped,
    ImportFailed,
    ExportFailed
}

public sealed record DiagnosticResult(string Id, string Guidance, bool Written);

public interface IDiagnosticLog
{
    Task<DiagnosticResult> WriteAsync(DiagnosticEvent kind, CancellationToken cancellationToken = default);
}
