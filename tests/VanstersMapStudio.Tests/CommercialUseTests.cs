using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using VanstersMapStudio.Core;
using Xunit;

namespace VanstersMapStudio.Tests;

public sealed class CommercialUseTests
{
    internal static MapSource Sample() => new()
    {
        Id = Guid.NewGuid(), Origin = SourceOrigin.ThirdParty, Provider = "Synthetic provider",
        DatasetVersion = "1", Licence = "Test terms", Attribution = "Credit the creator",
        AcquiredOn = new DateOnly(2026, 2, 11), PermittedUse = "Commercial video with credit"
    };

    internal static readonly string Digest = Convert.ToHexString(SHA256.HashData("fixture"u8));
    private static ExportLayer Layer(MapSource source, string name = "Water") =>
        new(new LayerSource(name, source.Id, true), Digest);

    [Fact]
    public void ExplicitReviewCoversSharedContentAndSurvivesJsonRoundTrip()
    {
        var source = Sample();
        var project = new AdventureProject("Trip", AdventureActivity.Hiking, "Trail", "North");
        project.Sources.Register(source);
        ExportLayer[] layers = [Layer(source), Layer(source, "Contours")];
        int prompts = 0;
        var allowed = project.CommercialUse.ReviewVisible(project.Sources, layers, review =>
        {
            prompts++;
            Assert.Equal("Water", review.Item.Layer.LayerName);
            Assert.Equal(source, review.Source);
            Assert.True(review.CanConfirm);
            return ReviewDecision.ConfirmCommercialVideoRights;
        });
        Assert.Equal(1, prompts);
        Assert.Equal(layers, allowed!.Value.ToArray());
        Assert.Single(project.CommercialUse.Approvals);

        var restored = JsonSerializer.Deserialize<CommercialUseReviews>(
            JsonSerializer.Serialize(project.CommercialUse))!;
        var sources = JsonSerializer.Deserialize<MapSourceRegistry>(JsonSerializer.Serialize(project.Sources))!;
        var current = Layer(source) with { ContentSha256 = Digest.ToLowerInvariant() };
        var result = restored.ReviewVisible(sources, [current], _ => throw new Exception("Already reviewed."));
        Assert.Equal(current, Assert.Single(result!.Value));
    }

    [Fact]
    public void ChangedIdentityContentOrTermsCannotReuseApproval()
    {
        var source = Sample();
        var reviews = new CommercialUseReviews();
        reviews.ReviewVisible(new([source]), [Layer(source)], _ => ReviewDecision.ConfirmCommercialVideoRights);
        MapSource[] changed =
        [
            source with { Id = Guid.NewGuid() }, source with { Provider = "Other" },
            source with { DatasetVersion = "2" }, source with { Licence = "Revised" },
            source with { PermittedUse = "Unknown" }, source with { Attribution = "Revised credit" },
            source with { PublicUrl = "https://atlas.example/terms" }
        ];
        foreach (var updated in changed)
            Assert.Null(reviews.ReviewVisible(new([updated]), [Layer(updated)], _ => ReviewDecision.Cancel));

        var modified = Layer(source) with { ContentSha256 = Convert.ToHexString(SHA256.HashData("changed"u8)) };
        Assert.Null(reviews.ReviewVisible(new([source]), [modified], _ => ReviewDecision.Cancel));
    }

    [Fact]
    public void HiddenAndLocalLayersDoNotPromptAndHidingOnlyAffectsThisAttempt()
    {
        var map = Sample() with { PermittedUse = "Unknown" };
        var gpx = Sample() with { Origin = SourceOrigin.UserRecording };
        var art = Sample() with { Origin = SourceOrigin.OriginalArtwork };
        var sources = new MapSourceRegistry([map, gpx, art]);
        var reviews = new CommercialUseReviews();
        ExportLayer[] layers = [new(new("Hidden", Guid.NewGuid(), false), null),
            Layer(gpx, "Track"), Layer(map), Layer(art, "Artwork")];
        var result = reviews.ReviewVisible(sources, layers, review =>
        {
            Assert.Equal("Water", review.Item.Layer.LayerName);
            return ReviewDecision.HideLayer;
        });
        Assert.Equal(new[] { layers[1], layers[3] }, result!.Value.ToArray());
        Assert.Empty(reviews.Approvals);
        Assert.Null(reviews.ReviewVisible(sources, layers, _ => ReviewDecision.Cancel));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1234")]
    [InlineData("XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX")]
    public void CannotConfirmUnverifiableContent(string? hash)
    {
        var source = Sample();
        var reviews = new CommercialUseReviews();
        var layer = Layer(source) with { ContentSha256 = hash };
        Assert.Null(reviews.ReviewVisible(new([source]), [layer], review =>
        {
            Assert.False(review.CanConfirm);
            return ReviewDecision.ConfirmCommercialVideoRights;
        }));
        Assert.Empty(reviews.Approvals);
    }

    [Fact]
    public void UnknownTermsCannotBeApprovedOrRestored()
    {
        foreach (var source in new[] { Sample() with { Licence = " unknown " }, Sample() with { PermittedUse = "Unknown" } })
        {
            var reviews = new CommercialUseReviews();
            Assert.Null(reviews.ReviewVisible(new([source]), [Layer(source)], review =>
            {
                Assert.False(review.CanConfirm);
                return ReviewDecision.ConfirmCommercialVideoRights;
            }));
            Assert.Empty(reviews.Approvals);
            Assert.Throws<ArgumentException>(() => new CommercialUseReviews([new(source, Digest)]));
        }
    }

    [Fact]
    public void UnknownSourceBlocksAndCancelledBatchDoesNotCommitEarlierReviews()
    {
        var first = Sample();
        var missing = Sample();
        var reviews = new CommercialUseReviews();
        var result = reviews.ReviewVisible(new([first]), [Layer(first), Layer(missing, "Roads")], review =>
        {
            if (review.Item.Layer.LayerName == "Roads")
            {
                Assert.Null(review.Source);
                Assert.False(review.CanConfirm);
            }
            return ReviewDecision.ConfirmCommercialVideoRights;
        });
        Assert.Null(result);
        Assert.Empty(reviews.Approvals);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(65)]
    public void InvalidSavedDigestRejectsTheEntireApprovalList(int length)
    {
        var valid = new CommercialUseApproval(Sample(), Digest);
        var malformed = new CommercialUseApproval(Sample(), new string('A', length));
        string json = JsonSerializer.Serialize(new { Approvals = new[] { valid, malformed } });
        Assert.Throws<ArgumentException>(() => JsonSerializer.Deserialize<CommercialUseReviews>(json));
    }

    [Fact]
    public void MissingSavedLicenceSnapshotCannotInheritAnotherApproval()
    {
        var valid = new CommercialUseApproval(Sample(), Digest);
        string json = JsonSerializer.Serialize(new
        {
            Approvals = new object[] { valid, new { ContentSha256 = Digest } }
        });
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CommercialUseReviews>(json));
    }

}
