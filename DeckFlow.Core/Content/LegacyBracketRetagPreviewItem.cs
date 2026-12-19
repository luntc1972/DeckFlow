namespace DeckFlow.Core.Content;

/// <summary>Identifies a selected item and its projected distillation cost.</summary>
/// <param name="KeyType">The content source type.</param>
/// <param name="Key">The upstream content identifier.</param>
/// <param name="BracketTags">The current bracket tags as stored.</param>
/// <param name="ProjectedCostUsd">The projected full distillation cost in US dollars.</param>
/// <param name="HasTranscript">Whether a transcript was available for the projection.</param>
public sealed record LegacyBracketRetagPreviewItem(
    string KeyType,
    string Key,
    IReadOnlyList<string> BracketTags,
    decimal ProjectedCostUsd,
    bool HasTranscript);
