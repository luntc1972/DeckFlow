namespace DeckFlow.CLI.AgentTools;

/// <summary>Tool output before envelope construction.</summary>
/// <param name="Data">Structured output.</param>
/// <param name="Packet">Optional prompt packet.</param>
/// <param name="Warnings">Nonfatal diagnostics.</param>
/// <param name="ErrorMessage">Tool failure message, or null on success.</param>
public sealed record AgentToolOutcome(object? Data, string? Packet, IReadOnlyList<string> Warnings, string? ErrorMessage);
