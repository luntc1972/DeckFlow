namespace DeckFlow.Core.Manabase;

/// <summary>A three-way comparison on one shared, physical-slot-keyed trial schedule.</summary>
public sealed record CommanderGoalComparisonResult(
    string SlotId,
    string BaselineCard,
    string ProposalCard,
    IReadOnlyList<string> SlotOrder,
    int Seed,
    int Trials,
    CommanderGoalVariantResult Baseline,
    CommanderGoalVariantResult Neutral,
    CommanderGoalVariantResult Proposal,
    CommanderGoalContrast NeutralVsBaseline,
    CommanderGoalContrast ProposalVsBaseline,
    CommanderGoalContrast ProposalVsNeutral);
