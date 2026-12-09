using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Orchestration;

/// <summary>
/// Identifies an approved artifact to copy into the private KB root and mark as exported.
/// </summary>
public sealed record ApprovedArtifact
{
    /// <summary>Gets the natural key type.</summary>
    public required string NaturalKeyType { get; init; }

    /// <summary>Gets the natural key value.</summary>
    public required string NaturalKeyValue { get; init; }

    /// <summary>Gets the relative artifact path.</summary>
    public required string ArtifactPath { get; init; }

    /// <summary>
    /// Creates an approved-artifact projection from a content site-index row.
    /// </summary>
    /// <param name="row">Approved content site-index row.</param>
    /// <returns>The artifact path and natural key used by Publish.</returns>
    public static ApprovedArtifact From(ContentSiteIndexRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var (naturalKeyType, naturalKeyValue) = GetNaturalKey(row);
        return new ApprovedArtifact
        {
            NaturalKeyType = naturalKeyType,
            NaturalKeyValue = naturalKeyValue,
            ArtifactPath = row.ArtifactPath,
        };
    }

    private static (string NaturalKeyType, string NaturalKeyValue) GetNaturalKey(ContentSiteIndexRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.YoutubeVideoId))
        {
            return (ContentSourceType.Youtube, row.YoutubeVideoId);
        }

        if (!string.IsNullOrWhiteSpace(row.RssGuid))
        {
            return (ContentSourceType.Podcast, row.RssGuid);
        }

        throw new InvalidOperationException($"Content site-index row {row.Id} has no natural key.");
    }
}
