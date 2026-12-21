using DeckFlow.Core.Models;

namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Returns the results of a deck-primer packet build.
/// </summary>
/// <param name="InputSummary">Short summary of the loaded deck and selected primer target.</param>
/// <param name="SuggestedChatTitle">Suggested conversation title for the downstream AI chat.</param>
/// <param name="RequestContextText">Round-trip request context persisted into primer zip artifacts.</param>
/// <param name="PromptTextsByPlatform">Enabled-platform prompt texts keyed by <see cref="AiPlatform.Key"/>.</param>
/// <param name="TimingSummary">Human-readable timing summary for upstream work.</param>
/// <param name="ImportWarning">Optional warning surfaced when deck import succeeds with caveats.</param>
/// <param name="ResolvedCommanderName">Resolved commander name when known.</param>
/// <param name="DecklistText">Normalized decklist text block.</param>
/// <param name="DeckMultisetHash">Deck-only multiset hash of the generation deck, used by the controller
/// to re-arm the staleness hidden field and persist the hash into the download zip.</param>
// Why: this positional record must stay JSON-round-trippable; do not convert properties to get-only
// accessors because System.Text.Json drops get-only positional members in modern runtimes.
// PromptTextsByPlatform intentionally contains only the currently enabled AI platforms.
public sealed record DeckPrimerPacketResult(
    string InputSummary,
    string SuggestedChatTitle,
    string RequestContextText,
    IReadOnlyDictionary<string, string> PromptTextsByPlatform,
    string? TimingSummary,
    string? ImportWarning = null,
    string? ResolvedCommanderName = null,
    string? DecklistText = null,
    string? DeckMultisetHash = null);
