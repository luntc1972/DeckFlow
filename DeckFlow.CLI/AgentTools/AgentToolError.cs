namespace DeckFlow.CLI.AgentTools;

/// <summary>Machine-readable failure code and operator-facing message.</summary>
/// <param name="Code">Failure category.</param>
/// <param name="Message">Description of the failure.</param>
public sealed record AgentToolError(string Code, string Message);
