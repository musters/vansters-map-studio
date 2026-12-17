using System;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core;

public static class ContentHash
{
    public static bool IsValid(string? digest) =>
        digest is { Length: SHA256.HashSizeInBytes * 2 } && digest.AsSpan().IndexOfAnyExcept(
            "0123456789abcdefABCDEF".AsSpan()) < 0;
}

[JsonConverter(typeof(JsonStringEnumConverter<AssetKind>))]
public enum AssetKind { Gpx, Map, Icon }

public sealed record ProjectAsset(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] AssetKind Kind,
    [property: JsonRequired] Guid SourceId,
    [property: JsonRequired] string RelativePath,
    [property: JsonRequired] long ByteCount,
    [property: JsonRequired] string Sha256);
