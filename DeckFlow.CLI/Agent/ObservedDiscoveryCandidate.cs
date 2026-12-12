using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>A discovery candidate admitted to the session.</summary>
/// <param name="Name">Card name.</param>
/// <param name="OracleId">Scryfall Oracle ID.</param>
/// <param name="ScryfallId">Scryfall card ID.</param>
/// <param name="ManaValue">Card mana value.</param>
/// <param name="TypeLine">Card type line.</param>
/// <param name="ColorIdentity">Card color identity.</param>
/// <param name="CommanderLegality">Commander legality.</param>
/// <param name="Roles">Roles assigned to the card.</param>
/// <param name="Evidence">Evidence generated without commander category text.</param>
/// <param name="CommanderCategoryEvidence">Evidence strings containing untrusted category text.</param>
/// <param name="CommanderObservationCount">Number of commander observations.</param>
/// <param name="MaxCategoryDeckCount">Largest deck count among associated categories.</param>
/// <param name="CommanderCategories">Untrusted source categories.</param>
public sealed record ObservedDiscoveryCandidate(
    string Name,
    string? OracleId,
    string? ScryfallId,
    double ManaValue,
    string TypeLine,
    IReadOnlyList<string> ColorIdentity,
    string CommanderLegality,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<AgentUntrustedText> CommanderCategoryEvidence,
    int CommanderObservationCount,
    int MaxCategoryDeckCount,
    IReadOnlyList<AgentUntrustedText> CommanderCategories);
