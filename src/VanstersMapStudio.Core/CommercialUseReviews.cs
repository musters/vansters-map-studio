using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core;

// The asset reader supplies a fresh digest of the content pinned for this job.
// Never use the saved approval's digest as evidence of current content.
public sealed record ExportLayer(LayerSource Layer, string? ContentSha256);

public sealed record CommercialUseApproval(
    [property: JsonRequired] MapSource ReviewedSource,
    [property: JsonRequired] string ContentSha256);

public enum ReviewDecision { Cancel, HideLayer, ConfirmCommercialVideoRights }

public sealed record LicenceReview(ExportLayer Item, MapSource? Source)
{
    // Unknown is an explicit metadata placeholder. Only the user can interpret actual terms.
    internal static bool MissingTerms(MapSource source) =>
        string.Equals(source.Licence.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(source.PermittedUse.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);

    public bool CanConfirm => Source is { IsLocal: false } && !MissingTerms(Source) &&
        CommercialUseReviews.ValidDigest(Item.ContentSha256);

    public string Message => Source == null ? "Link a registered source before approving this layer."
        : MissingTerms(Source) ? "Record the licence and permitted use before approving this layer."
        : !CommercialUseReviews.ValidDigest(Item.ContentSha256) ? "Verify the source file before approving this layer."
        : "Review the terms for this version of the source. If permission is uncertain, hide the layer or cancel.";
}

public sealed class CommercialUseReviews
{
    private readonly HashSet<CommercialUseApproval> _approvals = new();
    public ImmutableArray<CommercialUseApproval> Approvals => [.. _approvals];

    public CommercialUseReviews() { }

    [JsonConstructor]
    public CommercialUseReviews(ImmutableArray<CommercialUseApproval> approvals)
    {
        if (approvals.IsDefault)
            throw new ArgumentException("Missing commercial use reviews.", nameof(approvals));
        foreach (var approval in approvals)
        {
            if (approval?.ReviewedSource is not { IsLocal: false } source || !ValidDigest(approval.ContentSha256))
                throw new ArgumentException("Invalid commercial use review.", nameof(approvals));
            source.Validate();
            if (LicenceReview.MissingTerms(source))
                throw new ArgumentException("Cannot restore approval for unknown terms.", nameof(approvals));
            _approvals.Add(approval with { ContentSha256 = approval.ContentSha256.ToUpperInvariant() });
        }
    }

    internal static bool ValidDigest(string? digest) =>
        digest is { Length: SHA256.HashSizeInBytes * 2 } && digest.AsSpan().IndexOfAnyExcept(
            "0123456789abcdefABCDEF".AsSpan()) < 0;

    // Only the returned layers may enter the export. Hiding is scoped to this
    // attempt. Cancellation discards pending reviews and returns no layer set.
    public ImmutableArray<ExportLayer>? ReviewVisible(MapSourceRegistry sources,
        IEnumerable<ExportLayer> layers, Func<LicenceReview, ReviewDecision> ask)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(ask);
        var pending = new HashSet<CommercialUseApproval>();
        var included = ImmutableArray.CreateBuilder<ExportLayer>();
        foreach (var item in layers)
        {
            var layer = item.Layer;
            if (!layer.IsVisible)
                continue;
            ArgumentException.ThrowIfNullOrWhiteSpace(layer.LayerName);
            var source = sources.Find(layer.SourceId);
            if (source is { IsLocal: true })
            {
                included.Add(item);
                continue;
            }

            var review = new LicenceReview(item, source);
            var key = review.CanConfirm
                ? new CommercialUseApproval(source!, item.ContentSha256!.ToUpperInvariant())
                : null;
            if (key != null && (_approvals.Contains(key) || pending.Contains(key)))
            {
                included.Add(item);
                continue;
            }

            var decision = ask(review);
            if (decision == ReviewDecision.HideLayer)
                continue;
            if (decision != ReviewDecision.ConfirmCommercialVideoRights || key == null)
                return null;

            pending.Add(key);
            included.Add(item);
        }

        _approvals.UnionWith(pending);
        return included.ToImmutable();
    }
}
