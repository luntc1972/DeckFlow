using System.Text.Json.Serialization;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>The waiting entry and deck names affected by a successful removal.</summary>
internal sealed record RulingRemoveData(
    string RulingsFolder,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WaitingRuling? RemovedWaitingEntry,
    IReadOnlyList<string> RemovedDeckNames);
