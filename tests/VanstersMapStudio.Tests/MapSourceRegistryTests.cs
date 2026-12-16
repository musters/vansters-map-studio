using System;
using System.Text.Json;
using VanstersMapStudio.Core;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class MapSourceRegistryTests
{
    private static MapSource Sample() => new()
    {
        Id = Guid.NewGuid(),
        Origin = SourceOrigin.ThirdParty,
        Provider = "Synthetic atlas",
        DatasetVersion = "2026.2",
        Licence = "Fixture terms",
        Attribution = "Credit the atlas",
        AcquiredOn = new DateOnly(2026, 5, 12),
        PermittedUse = "Unknown",
        PublicUrl = "https://atlas.example/maps/2026"
    };

    [Theory]
    [InlineData(SourceOrigin.UserRecording)]
    [InlineData(SourceOrigin.OriginalArtwork)]
    public void LocalSourcesRoundTripWithoutPublicUrls(SourceOrigin origin)
    {
        var local = Sample() with { Origin = origin, Provider = "Creator", PublicUrl = null };
        var registry = new MapSourceRegistry([local]);
        var restored = JsonSerializer.Deserialize<MapSourceRegistry>(JsonSerializer.Serialize(registry))!;
        var source = Assert.Single(restored.Records);
        Assert.Equal(local, source);
        Assert.True(source.IsLocal);
        Assert.Null(source.PublicUrl);
    }

    [Fact]
    public void VisibleLayersResolveByStableIdInCompositionOrderAfterRoundTrip()
    {
        var atlas = Sample();
        var offline = Sample() with { PublicUrl = null, DatasetVersion = "2025.1" };
        var registry = new MapSourceRegistry([atlas, offline]);
        LayerSource[] layers =
        [
            new("Terrain", offline.Id, true),
            new("Water", atlas.Id, true),
            new("Hidden", Guid.NewGuid(), false),
            new("Roads", atlas.Id, true)
        ];

        var restored = JsonSerializer.Deserialize<MapSourceRegistry>(JsonSerializer.Serialize(registry))!;
        var links = JsonSerializer.Deserialize<LayerSource[]>(JsonSerializer.Serialize(layers))!;
        var visible = restored.ResolveVisible(links);
        Assert.Equal(3, visible.Length);
        Assert.Equal(new ResolvedLayerSource("Terrain", offline), visible[0]);
        Assert.False(visible[0].Source.IsLocal);
        Assert.Equal(new ResolvedLayerSource("Water", atlas), visible[1]);
        Assert.Equal(new ResolvedLayerSource("Roads", atlas), visible[2]);
        Assert.Same(visible[1].Source, visible[2].Source);

        links[2] = links[2] with { IsVisible = true };
        var error = Assert.Throws<InvalidOperationException>(() => restored.ResolveVisible(links));
        Assert.Contains("Hidden", error.Message);
        Assert.Contains("hide", error.Message);
    }

    [Fact]
    public void RegistriesAreProjectLocalAndDuplicateIdsNeverReplaceMetadata()
    {
        var project = new AdventureProject("First", AdventureActivity.Hiking, "Loop", "Test region");
        var other = new AdventureProject("Second", AdventureActivity.Hiking, "Lake", "Test region");
        var source = Sample();
        project.Sources.Register(source);
        var collision = source with { Licence = "Different terms" };
        Assert.Throws<ArgumentException>(() => project.Sources.Register(collision));
        Assert.Throws<ArgumentException>(() => new MapSourceRegistry([source, collision]));
        Assert.Equal(source, Assert.Single(project.Sources.Records));
        Assert.Empty(other.Sources.Records);
        Assert.Throws<InvalidOperationException>(() =>
            other.Sources.ResolveVisible([new("Trail", source.Id, true)]));
    }

    [Fact]
    public void RejectsMissingMetadataBeforeRegistration()
    {
        var registry = new MapSourceRegistry();
        var source = Sample();
        MapSource[] invalid =
        [
            source with { Id = Guid.Empty }, source with { Origin = (SourceOrigin)99 },
            source with { Provider = " " }, source with { DatasetVersion = "" },
            source with { Licence = "" }, source with { Attribution = " " },
            source with { AcquiredOn = default }, source with { PermittedUse = "" }
        ];
        foreach (var record in invalid)
            Assert.ThrowsAny<ArgumentException>(() => registry.Register(record));
        Assert.Empty(registry.Records);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MapSource>("{}"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<LayerSource>("{}"));
    }

    [Theory]
    [InlineData(@"C:\private\track.gpx")]
    [InlineData("file:///C:/private/map.png")]
    [InlineData("https://user:secret@atlas.example/data")]
    [InlineData("http://localhost/data")]
    [InlineData("ftp://atlas.example/map")]
    [InlineData("relative/path")]
    public void PublicUrlRejectsPathsCredentialsAndNonWebLinks(string url)
    {
        var registry = new MapSourceRegistry();
        var error = Assert.Throws<ArgumentException>(() => registry.Register(Sample() with { PublicUrl = url }));
        Assert.DoesNotContain(url, error.Message);
        Assert.Empty(registry.Records);
    }
}
