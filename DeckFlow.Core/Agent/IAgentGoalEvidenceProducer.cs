namespace DeckFlow.Core.Agent;

/// <summary>Measures sealed goals for a baseline and candidate together.</summary>
public interface IAgentGoalEvidenceProducer
{
    /// <summary>Gets the goal kinds supported by this producer.</summary>
    IReadOnlyList<AgentGoalKind> GoalKinds { get; }

    /// <summary>Returns whether any stored measurements for these revisions and goals used inputs that have since changed. Returns false unless overridden.</summary>
    Task<bool> HasOutdatedEvidenceAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>Returns evidence or an omission for each requested goal index in both revisions.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken);
}
