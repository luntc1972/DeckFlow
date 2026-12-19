using DeckFlow.Core.Manabase;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Mana-base analysis and commander choices without Web presentation flags.</summary>
public sealed record ManabaseData(
    ManabaseReport? Report,
    ManabaseVerdict? Verdict,
    ManabaseRampDrawBudget? Budget,
    IReadOnlyList<CostSuggestion> Suggestions,
    IReadOnlyList<string> Unresolved,
    string? ImportWarning,
    bool CommanderSelectionRequired,
    IReadOnlyList<string> CommanderChoices,
    IReadOnlyList<string> NotAppliedOverrides,
    int? RequestedBracket,
    ManabaseBracketSource? RequestedBracketSource,
    string EffectiveMode)
{
    /// <summary>Gets the identifier of the Commander ruleset used by the command.</summary>
    public string CommanderRulesetId { get; init; } = string.Empty;

    /// <summary>Gets the effective date of the Commander ruleset used by the command.</summary>
    public DateOnly CommanderRulesetDate { get; init; }
}
