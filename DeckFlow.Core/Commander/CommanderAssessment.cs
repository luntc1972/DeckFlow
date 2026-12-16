namespace DeckFlow.Core.Commander;

/// <summary>The result of assessing a Commander deck against a ruleset snapshot.</summary>
/// <param name="RulesetId">The ruleset snapshot identifier.</param>
/// <param name="EffectiveDate">The effective date of the ruleset.</param>
/// <param name="Floor">The lowest eligible tier from 2 through 5 with no constraint reasons.</param>
/// <param name="IsProvisional">Whether combo evidence was unavailable and could raise the floor.</param>
/// <param name="FloorReasons">The constraint reasons for the tier one below the floor, or an empty list at floor 2.</param>
/// <param name="TargetTier">The chosen target tier, if supplied.</param>
/// <param name="TargetReasons">The constraint reasons for the chosen target tier, if supplied.</param>
/// <param name="BanFindings">The banned cards found in the deck and its companion slot.</param>
/// <param name="ReviewExtraTurnCards">The extra-turn cards that led to inferred intent.</param>
/// <param name="CompetitiveIntent">The caller's competitive intent, if supplied.</param>
/// <param name="Facts">The detected deck facts used to evaluate the constraints.</param>
public sealed record CommanderAssessment(
    string RulesetId,
    DateOnly EffectiveDate,
    int Floor,
    bool IsProvisional,
    IReadOnlyList<CommanderConstraintReason> FloorReasons,
    int? TargetTier,
    IReadOnlyList<CommanderConstraintReason> TargetReasons,
    IReadOnlyList<CommanderBanFinding> BanFindings,
    IReadOnlyList<string> ReviewExtraTurnCards,
    bool? CompetitiveIntent,
    CommanderDeckFacts Facts);
