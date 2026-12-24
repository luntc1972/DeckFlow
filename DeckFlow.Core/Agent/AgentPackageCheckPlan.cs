namespace DeckFlow.Core.Agent;

/// <summary>Describes the current package check and the action available to the caller.</summary>
/// <param name="Action">The action the caller can take.</param>
/// <param name="PackageVerification">The current verification result.</param>
/// <param name="EvidenceId">The selected evidence ID when the action is Attach.</param>
/// <param name="Candidate">The candidate revision when the action is Observe.</param>
public sealed record AgentPackageCheckPlan(
    AgentPackageCheckAction Action,
    AgentPackageVerification PackageVerification,
    Guid? EvidenceId = null,
    AgentDeckRevision? Candidate = null);
