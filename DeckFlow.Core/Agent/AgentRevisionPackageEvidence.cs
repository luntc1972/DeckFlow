namespace DeckFlow.Core.Agent;

/// <summary>The package evidence for a revision and whether stored observations disagree.</summary>
/// <param name="Evidence">The recorded or selected evidence, if available.</param>
/// <param name="HasConflict">Whether conflicting observations prevented selection.</param>
public sealed record AgentRevisionPackageEvidence(AgentEvidence<AgentComboInventory>? Evidence, bool HasConflict);
