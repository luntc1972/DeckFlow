namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed record RulingRemovalResult(
    WaitingRuling? RemovedWaitingEntry,
    IReadOnlyDictionary<string, DeckRuling> RemovedDeckRulings,
    bool WaitingEntryExists);
