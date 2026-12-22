namespace DeckFlow.Studio.Services.Agent;

/// <summary>A setup problem and its corrective action.</summary>
/// <param name="Kind">The kind of problem found.</param>
/// <param name="FixStep">The action that addresses the problem.</param>
public sealed record AgentSetupProblem(AgentSetupProblemKind Kind, string FixStep);
