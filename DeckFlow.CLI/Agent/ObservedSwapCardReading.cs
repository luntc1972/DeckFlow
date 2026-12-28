using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapCardReading(
    AgentUntrustedText Name, GoldfishCardStatus ReadingStatus, bool Approximate,
    IReadOnlyList<ObservedSwapOracleLine> UnreadLines);
