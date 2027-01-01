using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapComboOdds(
    AgentUntrustedText Meaning, IReadOnlyList<SwapTestComboOddsRowData> Rows,
    IReadOnlyList<AgentUntrustedText> TutorsCounted, IReadOnlyList<AgentUntrustedText> TutorsNotCounted,
    IReadOnlyList<IReadOnlyList<AgentUntrustedText>> CombosAdded, IReadOnlyList<IReadOnlyList<AgentUntrustedText>> CombosRemoved);
