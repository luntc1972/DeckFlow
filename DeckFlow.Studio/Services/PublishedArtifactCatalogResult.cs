namespace DeckFlow.Studio.Services;

/// <summary>Result of reading the published artifact catalog.</summary>
/// <param name="Root">Resolved knowledge base root, if available.</param>
/// <param name="NotConfigured">Whether the published content location is unavailable.</param>
/// <param name="Items">Published artifacts found in the catalog.</param>
/// <param name="Error">Optional catalog read error.</param>
public sealed record PublishedArtifactCatalogResult(
    string? Root, bool NotConfigured, IReadOnlyList<PublishedArtifactSummary> Items, string? Error = null);
