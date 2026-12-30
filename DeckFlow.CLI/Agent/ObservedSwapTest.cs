using System.Text.Json;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>A stored swap observation with provenance and the standalone comparison payload.</summary>
internal sealed record ObservedSwapTest(
    bool BracketDefaulted,
    string SimulatorVersion,
    string? ReadingsHash,
    string CardRulesHash,
    JsonElement Comparison,
    IReadOnlyList<AgentUntrustedText> Warnings);
