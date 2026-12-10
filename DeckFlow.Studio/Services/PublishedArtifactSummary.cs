namespace DeckFlow.Studio.Services;

/// <summary>Metadata and searchable text for a published artifact.</summary>
/// <param name="RelativePath">Path relative to the knowledge base root.</param>
/// <param name="SourceSlug">Source directory slug.</param>
/// <param name="Source">Display name of the source.</param>
/// <param name="Title">Display title of the artifact.</param>
/// <param name="Url">Optional source URL.</param>
/// <param name="VideoId">Optional source video identifier.</param>
/// <param name="GeneratedUtc">Optional artifact generation timestamp.</param>
/// <param name="Archetype">Archetype tags.</param>
/// <param name="Bracket">Bracket tags.</param>
/// <param name="CardCategory">Card category tags.</param>
/// <param name="SearchText">Combined text used for searching.</param>
/// <param name="ParseWarning">Whether artifact metadata is missing or malformed.</param>
public sealed record PublishedArtifactSummary(
    string RelativePath, string SourceSlug, string Source, string Title, string? Url,
    string? VideoId, DateTimeOffset? GeneratedUtc, IReadOnlyList<string> Archetype,
    IReadOnlyList<string> Bracket, IReadOnlyList<string> CardCategory, string SearchText,
    bool ParseWarning);
