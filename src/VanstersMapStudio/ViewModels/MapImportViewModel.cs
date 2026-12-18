using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VanstersMapStudio.Core;
using VanstersMapStudio.Core.Geography;
using VanstersMapStudio.Infrastructure;
using VanstersMapStudio.Mvvm;

namespace VanstersMapStudio.ViewModels;

public sealed class MapImportViewModel(string path, int? projectEpsg, bool reference = false) : ObservableObject
{
    public bool IsReference => reference;
    public string FileName => Path.GetFileName(path);
    public string GridHint => projectEpsg is int code ? $"Project grid · EPSG:{code}" : "Use the route’s WGS84 UTM grid.";
    public string Epsg { get; set; } = "";
    public string WorldPath { get; set => SetProperty(ref field, value); } = "";
    public string West { get; set; } = "";
    public string North { get; set; } = "";
    public string East { get; set; } = "";
    public string South { get; set; } = "";
    public bool Original { get; set; }
    public bool Approved { get; set; }
    public string Provider { get; set; } = "";
    public string Version { get; set; } = "";
    public string Licence { get; set; } = "";
    public string Credit { get; set; } = "";
    public string Permitted { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime? Acquired { get; set; } = DateTime.Today;
    public string Error { get; set => SetProperty(ref field, value); } = "";

    private MapSource BuildSource()
    {
        if (!Approved) throw new InvalidDataException("Confirm permission to copy this file into the project.");
        if (Acquired == null) throw new InvalidDataException("Choose an acquisition date.");
        if (string.IsNullOrWhiteSpace(Provider) || string.IsNullOrWhiteSpace(Version) ||
            string.IsNullOrWhiteSpace(Licence) || string.IsNullOrWhiteSpace(Credit) || string.IsNullOrWhiteSpace(Permitted))
            throw new InvalidDataException("Fill in the provider, version, licence, attribution and permitted use.");
        return new MapSource
        {
            Id = Guid.NewGuid(), Origin = !IsReference && Original ? SourceOrigin.OriginalArtwork : SourceOrigin.ThirdParty,
            Provider = Provider.Trim(), DatasetVersion = Version.Trim(), Licence = Licence.Trim(),
            Attribution = Credit.Trim(), PermittedUse = Permitted.Trim(), AcquiredOn = DateOnly.FromDateTime(Acquired.Value),
            PublicUrl = string.IsNullOrWhiteSpace(Url) ? null : Url.Trim()
        };
    }

    internal Task ImportReferenceAsync(ReferenceRouteStore store, CancellationToken token) =>
        store.ImportAsync(path, BuildSource(), token);

    internal Task ImportAsync(OfflineMapStore store, CancellationToken token)
    {
        var source = BuildSource();
        if (!int.TryParse(Epsg.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int epsg))
            throw new InvalidDataException("Enter the map’s numeric EPSG code.");
        var world = WorldPath.Trim();
        if (world.Length == 0)
        {
            var extent = new RasterExtent(epsg, Metres(West), Metres(North), Metres(East), Metres(South));
            return store.ImportAsync(path, source, _ => extent, token);
        }
        return store.ImportAsync(path, source, size =>
        {
            const int maxWorldBytes = 4096;
            using var file = File.OpenRead(world);
            if (file.Length > maxWorldBytes) throw new InvalidDataException("Select a six-line world file up to 4 KiB.");
            using var reader = new StreamReader(file);
            return RasterExtent.FromWorldFile(epsg, reader.ReadToEnd(), size);
        }, token);
    }

    private static double Metres(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out double metres) && double.IsFinite(metres)
            ? metres : throw new InvalidDataException("Enter all four outer edges in UTM metres or choose a world file.");
}
