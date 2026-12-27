namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Paired headline win rate differences from the do-nothing baseline.</summary>
/// <param name="Outgoing">Current deck minus baseline.</param>
/// <param name="Incoming">Variant deck minus baseline.</param>
public sealed record SwapContribution(SwapDifference Outgoing, SwapDifference Incoming);
