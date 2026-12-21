namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>A legal, classified card with the evidence used to rank it.</summary>
/// <param name="Name">Scryfall card name.</param>
/// <param name="OracleId">Oracle identity, shared across printings.</param>
/// <param name="ScryfallId">Selected printing identity.</param>
/// <param name="ManaValue">Top-level mana value.</param>
/// <param name="TypeLine">Scryfall type line.</param>
/// <param name="OracleText">Scryfall oracle text.</param>
/// <param name="ColorIdentity">Card color identity.</param>
/// <param name="CommanderLegality">Commander legality status.</param>
/// <param name="Roles">Assigned Cut Lab roles.</param>
/// <param name="Evidence">Search, classifier, and harvested evidence.</param>
/// <param name="CommanderObservationCount">Sum of harvested category observations.</param>
/// <param name="MaxCategoryDeckCount">Largest per-category distinct-deck count, a lower bound rather than a total.</param>
/// <param name="CommanderCategories">Distinct harvested category names.</param>
public sealed record DiscoveryCandidate(
    string Name,
    string? OracleId,
    string? ScryfallId,
    double ManaValue,
    string TypeLine,
    string? OracleText,
    IReadOnlyList<string> ColorIdentity,
    string CommanderLegality,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Evidence,
    int CommanderObservationCount,
    int MaxCategoryDeckCount,
    IReadOnlyList<string> CommanderCategories);
