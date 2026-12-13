using DeckFlow.Core.Manabase;

namespace DeckFlow.CLI.Agent;

/// <summary>Mana-base metrics for a stored deck.</summary>
/// <param name="ActualLands">Current land count.</param>
/// <param name="TargetLands">Estimated target land count.</param>
/// <param name="HasIssues">Whether the analysis found issues.</param>
/// <param name="Unresolved">Catalog names unresolved by the analysis.</param>
/// <param name="CommanderSelectionRequired">Whether the analysis requires commander selection.</param>
/// <param name="CommanderChoices">Eligible commander names from the catalog.</param>
/// <param name="RequestedBracket">Requested bracket.</param>
/// <param name="RequestedBracketSource">Source of the requested bracket.</param>
/// <param name="EffectiveMode">Mode used by the analysis.</param>
public sealed record ObservedManabase(
    int? ActualLands,
    double? TargetLands,
    bool? HasIssues,
    IReadOnlyList<string> Unresolved,
    bool CommanderSelectionRequired,
    IReadOnlyList<string> CommanderChoices,
    int? RequestedBracket,
    ManabaseBracketSource? RequestedBracketSource,
    ManabaseMode EffectiveMode);
