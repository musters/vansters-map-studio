using System;
using System.IO;
using System.Threading.Tasks;
using VanstersMapStudio.Core;

namespace VanstersMapStudio.ViewModels;

internal static class FailureNotice
{
    private const int ErrorDiskFull = unchecked((int)0x80070070);
    private const int ErrorHandleDiskFull = unchecked((int)0x80070027);

    internal static bool DiskFull(IOException error) => error.HResult is ErrorDiskFull or ErrorHandleDiskFull;

    // Only the event kind crosses into the local log. Keep any file or recovery details in the UI.
    internal static async Task<string> WithIdAsync(IDiagnosticLog? log, DiagnosticEvent kind, string message)
    {
        if (log == null) return message;
        try
        {
            var result = await log.WriteAsync(kind);
            return result.Written ? $"{message} ({result.Id})" :
                $"{message} Local log unavailable. ({result.Id})";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidOperationException or NotSupportedException or ArgumentException or
            OperationCanceledException or System.Security.SecurityException)
        {
            return $"{message} Local log unavailable.";
        }
    }
}
