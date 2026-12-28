namespace DeckFlow.Core.Manabase;

/// <summary>Paired goal outcomes with the named comparison variant on the right.</summary>
public sealed record CommanderGoalContrast(CommanderGoalPairedCounts CommanderCast, CommanderGoalPairedCounts? AnswerHold);
