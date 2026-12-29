using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>A decision the agent or run store refused.</summary>
/// <param name="PreviewId">The identifier of the proposal the owner tried to decide.</param>
/// <param name="Outcome">The outcome returned for the decision.</param>
/// <param name="Message">The exact reason, with labels for known revisions.</param>
public sealed record AgentDecisionRefusal(AgentPreviewId PreviewId, AgentWorkbenchOutcome Outcome, string Message);
