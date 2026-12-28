using System.Text.Json.Serialization;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>The saved ruling, its destinations, and the prior entries it replaced.</summary>
internal sealed record RulingSaveData(
    string Name,
    bool NameChecked,
    IReadOnlyList<string> Add,
    IReadOnlyList<string> Remove,
    string Reason,
    string Scope,
    string? DeckName,
    string RulingsFolder,
    bool SavedToWaitingList,
    bool SavedToDeck,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WaitingRuling? ReplacedWaitingEntry,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeckRuling? ReplacedDeckRuling,
    bool FirstRulingForDeck,
    IReadOnlyList<string> DecksWithEarlierCopy);
