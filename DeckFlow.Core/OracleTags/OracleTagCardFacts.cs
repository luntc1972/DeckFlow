namespace DeckFlow.Core.OracleTags;

/// <summary>Oracle card data used by role filters.</summary>
/// <param name="OracleId">Scryfall oracle identifier.</param>
/// <param name="Keywords">The card's Scryfall keywords.</param>
/// <param name="OracleText">Top-level oracle text, or face text joined with newlines when absent.</param>
public sealed record OracleTagCardFacts(Guid OracleId, IReadOnlyList<string> Keywords, string OracleText);
