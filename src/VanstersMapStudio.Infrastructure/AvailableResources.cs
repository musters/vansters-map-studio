using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VanstersMapStudio.Infrastructure;

[SupportedOSPlatform("windows")]
public static class AvailableResources
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, ExtendedVirtual;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool GetDiskFreeSpaceExW(string folder, out ulong available, out ulong total, out ulong free);

    public static long? MemoryBytes()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) && status.AvailablePhysical <= long.MaxValue
            ? (long)status.AvailablePhysical : null;
    }

    public static long? DiskBytes(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) ||
            !char.IsAsciiLetter(folder[0]) || folder[1] != ':') return null;
        try
        {
            if (new DriveInfo(folder[..1]).DriveType == DriveType.Network) return null;
            return GetDiskFreeSpaceExW(folder, out ulong bytes, out _, out _) && bytes <= long.MaxValue
                ? (long)bytes : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
