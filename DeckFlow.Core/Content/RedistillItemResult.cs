using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Content;

/// <summary>Reports the disposition of one targeted distillation.</summary>
/// <param name="KeyType">The content source type.</param>
/// <param name="Key">The upstream content identifier.</param>
/// <param name="Outcome">One of distilled, failed, not-found, or refused-metered.</param>
/// <param name="FailureReason">The reason the operation failed or was refused, if available.</param>
/// <param name="BracketTags">The replacement bracket tags on success.</param>
/// <param name="ClassifierAdvisory">The classifier's drop verdict and reason, when present.</param>
public sealed record RedistillItemResult(
    string KeyType,
    string Key,
    string Outcome,
    string? FailureReason = null,
    IReadOnlyList<string>? BracketTags = null,
    ClassificationResult? ClassifierAdvisory = null)
{
    /// <summary>The item was re-distilled and its output replaced.</summary>
    public const string Distilled = "distilled";
    /// <summary>The item failed; its previous output and status are kept.</summary>
    public const string Failed = "failed";
    /// <summary>No item matches the natural key, or the key type is unknown.</summary>
    public const string NotFound = "not-found";
    /// <summary>Refused because the provider is metered.</summary>
    public const string RefusedMetered = "refused-metered";
}
