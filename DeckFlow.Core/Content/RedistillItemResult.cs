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
    public const string Distilled = "distilled";
    public const string Failed = "failed";
    public const string NotFound = "not-found";
    public const string RefusedMetered = "refused-metered";
}
