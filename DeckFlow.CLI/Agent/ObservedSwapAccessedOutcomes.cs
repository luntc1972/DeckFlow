namespace DeckFlow.CLI.Agent;

/// <summary>Stores paired outcomes for games where either deck accessed a swapped card.</summary>
internal sealed record ObservedSwapAccessedOutcomes(int BothWin, int BeforeOnly, int AfterOnly, int NeitherWin);
