using System.Text.Json.Serialization;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>The waiting list, deck names and optional rulings for a requested deck.</summary>
internal sealed record RulingListData(
    string RulingsFolder,
    IReadOnlyList<WaitingRuling> WaitingList,
    IReadOnlyList<string> DeckNames,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DeckRuling>? DeckRulings);
