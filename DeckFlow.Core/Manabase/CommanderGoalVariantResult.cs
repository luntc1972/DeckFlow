namespace DeckFlow.Core.Manabase;

/// <summary>Results from one variant's independent keep and cast decisions on the shared schedule.</summary>
public sealed record CommanderGoalVariantResult(
    int CommanderCastTrials,
    int? AnswerHeldTrials,
    int? AnswerUnscoredTrials,
    IReadOnlyList<int> KeepsByAttempt);
