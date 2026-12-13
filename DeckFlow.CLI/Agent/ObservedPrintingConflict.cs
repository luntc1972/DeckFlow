using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;

namespace DeckFlow.CLI.Agent;

/// <summary>Printing mismatch between the two stored deck inputs.</summary>
/// <param name="CardName">Canonical card name.</param>
/// <param name="MoxfieldSetCode">Set code on the source entry.</param>
/// <param name="MoxfieldCollectorNumber">Collector number on the source entry.</param>
/// <param name="ArchidektSetCode">Set code on the target entry.</param>
/// <param name="ArchidektCollectorNumber">Collector number on the target entry.</param>
/// <param name="Resolution">Printing resolution state.</param>
public sealed record ObservedPrintingConflict(
    string CardName,
    AgentUntrustedText? MoxfieldSetCode,
    AgentUntrustedText? MoxfieldCollectorNumber,
    AgentUntrustedText? ArchidektSetCode,
    AgentUntrustedText? ArchidektCollectorNumber,
    PrintingChoice Resolution);
