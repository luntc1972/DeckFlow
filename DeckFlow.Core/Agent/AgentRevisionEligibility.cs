namespace DeckFlow.Core.Agent;

internal sealed record AgentRevisionEligibility(
    AgentRevisionEligibilityStatus Status,
    AgentEvaluationRevision Revision,
    AgentEvaluationResult Evaluation,
    IReadOnlyList<AgentEvaluationGate> Violations,
    IReadOnlyList<AgentEvaluationGate> Unknowns);
