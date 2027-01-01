namespace DeckFlow.CLI.AgentTools.Rulings;

/// <summary>Reports that an agent save would replace a ruling saved by the owner.</summary>
internal sealed class RulingSaveRefusedException(string message) : Exception(message);
