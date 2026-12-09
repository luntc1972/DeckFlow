namespace DeckFlow.CLI.AgentTools;

/// <summary>Indicates invalid input for an agent tool invocation.</summary>
/// <param name="message">The diagnostic describing the invalid input.</param>
public sealed class AgentToolInputException(string message) : Exception(message);
