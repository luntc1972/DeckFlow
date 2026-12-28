namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record RulingSaveResult(
    WaitingRuling? ReplacedWaitingEntry,
    DeckRuling? ReplacedDeckRuling,
    bool FirstRulingForDeck,
    IReadOnlyList<string> DecksWithEarlierCopy);
