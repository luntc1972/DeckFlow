namespace DeckFlow.Core.Goldfish;

/// <summary>Eliminations with the same cause and responsible seat.</summary>
/// <param name="Cause">Reason for elimination.</param>
/// <param name="ResponsibleSeat">Zero-based deck position of the source, if any.</param>
/// <param name="Count">Number of eliminations.</param>
public sealed record TableLoss(TableLossCause Cause, int? ResponsibleSeat, int Count);
