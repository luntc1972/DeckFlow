namespace DeckFlow.Core.Agent;

/// <summary>Allowlisted sealed run settings.</summary>
/// <param name="Bracket">Sealed Commander bracket, if set.</param>
/// <param name="CommanderRulesetId">Sealed Commander ruleset identifier, if set.</param>
/// <param name="GameChangerCatalogEffectiveDate">Sealed Game Changer catalog date, if set.</param>
public sealed record AgentContextSettings(
    int? Bracket,
    string? CommanderRulesetId,
    string? GameChangerCatalogEffectiveDate);
