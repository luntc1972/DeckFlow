namespace DeckFlow.CLI.Agent;

/// <summary>Structured Commander bracket assessment for a stored deck revision.</summary>
/// <param name="RulesetId">Identifier of the ruleset used for the assessment.</param>
/// <param name="EffectiveDate">Effective date of the ruleset.</param>
/// <param name="Floor">Lowest bracket supported by the available evidence.</param>
/// <param name="IsProvisional">Whether missing combo data could raise the bracket floor.</param>
/// <param name="ComboDataAvailable">Whether Commander Spellbook combo data was available.</param>
/// <param name="FloorReasons">Constraint reasons for the bracket floor.</param>
/// <param name="TargetTier">Bracket tier evaluated against the deck.</param>
/// <param name="TargetReasons">Constraint reasons for the target tier.</param>
/// <param name="BanFindings">Ban findings with names in the run catalog.</param>
/// <param name="ReviewExtraTurnCards">Extra-turn cards to review with names in the run catalog.</param>
/// <param name="OmittedBanFindingNames">Number of ban findings omitted because their names were absent from the run catalog.</param>
/// <param name="OmittedReviewExtraTurnCardNames">Number of extra-turn card names absent from the run catalog.</param>
public sealed record ObservedBracket(
    string RulesetId,
    DateOnly EffectiveDate,
    int Floor,
    bool IsProvisional,
    bool ComboDataAvailable,
    IReadOnlyList<ObservedBracketReason> FloorReasons,
    int? TargetTier,
    IReadOnlyList<ObservedBracketReason> TargetReasons,
    IReadOnlyList<ObservedBracketBanFinding> BanFindings,
    IReadOnlyList<string> ReviewExtraTurnCards,
    int OmittedBanFindingNames,
    int OmittedReviewExtraTurnCardNames);
