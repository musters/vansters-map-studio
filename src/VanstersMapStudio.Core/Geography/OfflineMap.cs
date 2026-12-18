using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using VanstersMapStudio.Core.Rendering;

namespace VanstersMapStudio.Core.Geography;

// Persist pixel edges in projected metres. The original sidecar is not needed on reopen.
public sealed record RasterExtent(int Epsg, double West, double North, double East, double South)
{
    [JsonIgnore] public MapPoint TopLeft => new(West, North);
    [JsonIgnore] public MapPoint BottomRight => new(East, South);

    public static RasterExtent FromWorldFile(int epsg, string text, FrameSize size)
    {
        using var reader = new StringReader(text);
        double Number() => double.TryParse(reader.ReadLine(), NumberStyles.Float, CultureInfo.InvariantCulture,
            out double value) && double.IsFinite(value) ? value :
            throw new InvalidDataException("Use a six-line world file with finite numbers and decimal points.");

        double x = Number(), rowRotation = Number(), columnRotation = Number(), y = Number();
        double centerX = Number(), centerY = Number();
        if (!string.IsNullOrWhiteSpace(reader.ReadToEnd()))
            throw new InvalidDataException("Expected only six world file coefficients.");
        if (rowRotation != 0 || columnRotation != 0)
            throw new InvalidDataException("Rotation and shear are unsupported. Export a north-up PNG from QGIS.");
        if (x <= 0 || y >= 0)
            throw new InvalidDataException("Use a positive horizontal and negative vertical pixel size for a north-up map.");
        double west = centerX - x / 2, north = centerY - y / 2;
        return new(epsg, west, north, west + size.Width * x, north + size.Height * y);
    }

    public void Validate(ProjectProjection projection) => projection.ValidateRaster(Epsg, TopLeft, BottomRight);
}

public sealed record OfflineMap(Guid AssetId, RasterExtent Extent, int Width, int Height);
