using System;
using System.Security.Cryptography;
using System.Text;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Rendering;

internal static unsafe partial class WindowsGraphics
{
    private const uint NormalWeight = 400, NormalStyle = 0, NormalStretch = 5;
    private const string TextLocale = "en-US";

    internal static Owned SystemFonts(nint factory, bool refresh = false)
    {
        const int getSystemFontCollection = 3;
        nint handle;
        var get = (delegate* unmanaged[Stdcall]<nint, nint*, int, int>)Methods(factory)[getSystemFontCollection];
        return new Owned(get(factory, &handle, refresh ? 1 : 0), handle);
    }

    private static Owned? Match(nint collection, string familyName)
    {
        const int findFamilyName = 5, getFontFamily = 4, getFirstMatchingFont = 7;
        uint index;
        int found;
        var find = (delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Methods(collection)[findFamilyName];
        fixed (char* name = familyName)
            Check(find(collection, name, &index, &found));
        if (found == 0) return null;

        nint family, font;
        var get = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Methods(collection)[getFontFamily];
        using var owner = new Owned(get(collection, index, &family), family);
        var match = (delegate* unmanaged[Stdcall]<nint, uint, uint, uint, nint*, int>)Methods(family)[getFirstMatchingFont];
        return new Owned(match(family, NormalWeight, NormalStretch, NormalStyle, &font), font);
    }

    private static bool Covers(nint font, Rune rune)
    {
        // Layout controls do not need a visible glyph.
        if (rune.Value is '\r' or '\n' or '\t' or 0x200C or 0x200D or
            >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF)
            return true;
        const int hasCharacter = 12;
        int found;
        var check = (delegate* unmanaged[Stdcall]<nint, uint, int*, int>)Methods(font)[hasCharacter];
        Check(check(font, (uint)rune.Value, &found));
        return found != 0;
    }

    private static Owned GetObject(nint instance, int slot)
    {
        nint value;
        var get = (delegate* unmanaged[Stdcall]<nint, nint*, int>)Methods(instance)[slot];
        return new Owned(get(instance, &value), value);
    }

    private static string LocalizedString(nint strings)
    {
        const int findLocaleName = 4, getStringLength = 7, getString = 8;
        const uint maxLength = 32768;
        uint index, length;
        int found;
        var find = (delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Methods(strings)[findLocaleName];
        fixed (char* locale = TextLocale)
            Check(find(strings, locale, &index, &found));
        if (found == 0) index = 0;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint*, int>)Methods(strings)[getStringLength])(strings, index, &length));
        if (length > maxLength) throw new InvalidOperationException("Font metadata exceeds the safety limit.");
        var buffer = new char[length + 1];
        var read = (delegate* unmanaged[Stdcall]<nint, uint, char*, uint, int>)Methods(strings)[getString];
        fixed (char* chars = buffer)
            Check(read(strings, index, chars, length + 1));
        return new string(buffer, 0, (int)length);
    }

    private static FontIdentity Identify(nint font)
    {
        const int getFontFamily = 3, getFamilyNames = 6, getFaceNames = 8, getInformationalStrings = 9;
        const uint versionStrings = 2, licenceDescription = 9;
        using var family = GetObject(font, getFontFamily);
        using var names = GetObject(family.Handle, getFamilyNames);
        using var faces = GetObject(font, getFaceNames);
        string? licence = Metadata(licenceDescription);
        string? digest = licence == null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(licence)));
        return new(LocalizedString(names.Handle), LocalizedString(faces.Handle), Metadata(versionStrings), digest)
        {
            LicenceDescription = licence
        };

        string? Metadata(uint id)
        {
            nint strings;
            int found;
            var get = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int*, int>)Methods(font)[getInformationalStrings];
            Check(get(font, id, &strings, &found));
            if (found == 0) return null;
            using var owner = new Owned(0, strings);
            string value = LocalizedString(strings);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
