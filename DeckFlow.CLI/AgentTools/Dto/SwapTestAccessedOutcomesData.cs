namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Counts paired outcomes in games where either deck accessed a swapped card.</summary>
internal sealed record SwapTestAccessedOutcomesData(int BothWin, int BeforeOnly, int AfterOnly, int NeitherWin);
