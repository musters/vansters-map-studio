using System;
using System.IO;

namespace VanstersMapStudio.Core;

// Validate stored references independently of the machine-specific project root.
// The Windows store additionally enforces containment when opening each handle.
public static class ManagedAssetPath
{
    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    public static string Validate(string reference)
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
        return path;
    }

    private static bool IsDevice(string component)
    {
        var stem = component.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3]));
    }

    private static IOException InvalidReference() =>
        new("Use a project-relative file under Assets without traversal, device names or links.");
}
