namespace DeckFlow.CLI.Agent;

internal sealed record AgentRulingSaveReply(
    Guid SaveId,
    Guid CardId,
    string CardName,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    string Scope,
    string? DeckName,
    bool SavedToWaitingList,
    bool SavedToDeck,
    bool ReplacedDeckRuling,
    bool FirstRulingForDeck,
    AgentRulingUntrusted Untrusted);
