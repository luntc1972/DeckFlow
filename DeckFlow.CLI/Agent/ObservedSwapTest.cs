using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed record ObservedSwapTest(
    int Bracket, bool BracketDefaulted, int Seed, string SimulatorVersion,
    int HeadlineTurn, int? OpponentDelay, ObservedSwapTrust TrustCheck, ObservedSwapInteraction Interaction,
    IReadOnlyList<ObservedSwapVariant> Variants, IReadOnlyList<AgentUntrustedText> Warnings);
