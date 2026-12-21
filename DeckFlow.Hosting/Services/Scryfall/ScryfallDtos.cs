using System.Text.Json.Serialization;

namespace DeckFlow.Web.Services;

/// <summary>
/// Container for the Scryfall sets endpoint.
/// </summary>
public sealed record ScryfallSetListResponse(List<ScryfallSet> Data);

/// <summary>
/// Represents a Scryfall set payload.
/// </summary>
public sealed record ScryfallSet(
    string Code,
    string Name,
    [property: JsonPropertyName("released_at")] string? ReleasedAt,
    [property: JsonPropertyName("set_type")] string? SetType,
    [property: JsonPropertyName("card_count")] int CardCount,
    [property: JsonPropertyName("digital")] bool Digital);

/// <summary>
/// Container for a Scryfall rulings list response.
/// </summary>
public sealed record ScryfallRulingsResponse(List<ScryfallRuling> Data);

/// <summary>
/// Represents a single Scryfall ruling (WOTC-sourced clarification).
/// </summary>
public sealed record ScryfallRuling(
    [property: JsonPropertyName("published_at")] string? PublishedAt,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("comment")] string? Comment);

/// <summary>
/// Identifies a specific printing of a card by set code and collector number for a collection lookup.
/// </summary>
public sealed record ScryfallPrintingIdentifier(
    [property: JsonPropertyName("set")] string Set,
    [property: JsonPropertyName("collector_number")] string CollectorNumber);
