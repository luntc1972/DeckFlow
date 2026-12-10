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
    string EffectiveMode);
