using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace VanstersMapStudio.Infrastructure;

// Only for managed project references. The caller supplies the trusted folder
// selected for this project, never a root taken from a project document.
[SupportedOSPlatform("windows")]
public sealed class ProjectAssets : IDisposable
{
    private const int StreamBufferBytes = 4096;
    private readonly SafeFileHandle _root;
    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    public ProjectAssets(string projectRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        if (!Path.IsPathFullyQualified(projectRoot))
            throw new ArgumentException("Select an absolute project folder.", nameof(projectRoot));
        _root = Native.OpenDirectory(Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot)));
    }

    public FileStream OpenRead(string reference) => Open(reference, create: false);
    public FileStream CreateNew(string reference) => Open(reference, create: true);
    public void Dispose() => _root.Dispose();

    private FileStream Open(string reference, bool create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        string path = reference.Replace('/', '\\');
        if (path.Length > ushort.MaxValue / sizeof(char) ||
            !path.StartsWith(@"Assets\", StringComparison.OrdinalIgnoreCase))
            throw InvalidReference();

        foreach (string part in path.Split('\\'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(InvalidChars) >= 0 || IsDevice(part))
                throw InvalidReference();
        }

        // Every open starts from the same pinned root. Never reopen a checked
        // path by name, even after creating a missing parent directory.
        if (create)
        {
            for (int i = path.IndexOf('\\'); i >= 0; i = path.IndexOf('\\', i + 1))
            {
                using var directory = Native.OpenRelative(_root, path.AsSpan(0, i), directory: true, create: true);
            }
        }

        var handle = Native.OpenRelative(_root, path, directory: false, create);
        try
        {
            return new FileStream(handle, create ? FileAccess.Write : FileAccess.Read, bufferSize: StreamBufferBytes, isAsync: true);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static bool IsDevice(string component)
    {
        var stem = component.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3]));
    }

    private static IOException InvalidReference() =>
        new("Use a project-relative file under Assets without traversal, device names or links.");

    private static unsafe class Native
    {
        private const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        private const uint Traverse = 0x20, ReadAttributes = 0x80;
        private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
        private const uint CaseInsensitive = 0x40, DontReparse = 0x1000;
        private const uint FileOpen = 1, FileCreate = 2, FileOpenIf = 3;
        private const uint DirectoryFile = 1, NonDirectoryFile = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        private struct UnicodeString
        {
            internal ushort Length, MaximumLength;
            internal char* Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ObjectAttributes
        {
            internal uint Length;
            internal nint Root;
            internal UnicodeString* Name;
            internal uint Attributes;
            internal nint SecurityDescriptor, SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            internal FileAttributes Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share,
            nint security, FileMode mode, uint flags, nint template);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ntdll.dll", ExactSpelling = true)]
        private static extern int NtCreateFile(out SafeFileHandle handle, uint access, ref ObjectAttributes attributes,
            out IoStatus status, nint allocationSize, uint fileAttributes, FileShare share, uint disposition,
            uint options, nint eaBuffer, uint eaLength);

        [StructLayout(LayoutKind.Sequential)]
        private struct IoStatus { internal nint Status, Information; }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("ntdll.dll", ExactSpelling = true)]
        private static extern uint RtlNtStatusToDosError(int status);

        internal static SafeFileHandle OpenDirectory(string path)
        {
            var handle = CreateFileW(path, Traverse | ReadAttributes, FileShare.ReadWrite, 0,
                FileMode.Open, BackupSemantics | OpenReparsePoint, 0);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastPInvokeError();
                handle.Dispose();
                throw Failure(error);
            }
            return CheckHandle(handle, true);
        }

        internal static SafeFileHandle OpenRelative(SafeFileHandle root, ReadOnlySpan<char> path,
            bool directory, bool create)
        {
            bool retained = false;
            try
            {
                root.DangerousAddRef(ref retained);
                fixed (char* buffer = path)
                {
                    ushort bytes = checked((ushort)(path.Length * sizeof(char)));
                    var name = new UnicodeString { Buffer = buffer, Length = bytes, MaximumLength = bytes };
                    var attributes = new ObjectAttributes
                    {
                        Length = (uint)sizeof(ObjectAttributes), Root = root.DangerousGetHandle(),
                        Name = &name, Attributes = CaseInsensitive | DontReparse
                    };
                    int status = NtCreateFile(out var handle,
                        directory ? Traverse | ReadAttributes : create ? GenericWrite | ReadAttributes : GenericRead,
                        ref attributes, out _, 0, 0, directory ? FileShare.ReadWrite : FileShare.Read,
                        directory ? FileOpenIf : create ? FileCreate : FileOpen,
                        directory ? DirectoryFile : NonDirectoryFile, 0, 0);
                    if (status < 0)
                    {
                        handle.Dispose();
                        throw Failure((int)RtlNtStatusToDosError(status));
                    }
                    return CheckHandle(handle, directory);
                }
            }
            finally
            {
                if (retained) root.DangerousRelease();
            }
        }

        private static SafeFileHandle CheckHandle(SafeFileHandle handle, bool directory)
        {
            try
            {
                if (!GetFileInformationByHandle(handle, out var info))
                    throw Failure(Marshal.GetLastPInvokeError());
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    info.Attributes.HasFlag(FileAttributes.Directory) != directory ||
                    (!directory && info.Links != 1))
                    throw InvalidReference();
                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        private static IOException Failure(int code) =>
            new("Cannot open the managed asset. Check its location, permissions and links.", new Win32Exception(code));
    }
}
