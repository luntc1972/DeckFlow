using DeckFlow.Core.Agent;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentGoalEvidenceProducerFixture : IAgentGoalEvidenceProducer
{
    internal const string Omission = "Knowledge snapshot not identifiable.";

    public IReadOnlyList<AgentGoalKind> GoalKinds { get; } =
        [AgentGoalKind.RoleCount, AgentGoalKind.Castability, AgentGoalKind.StrategicAssessment, AgentGoalKind.RequiredPackage];

    internal int Calls { get; private set; }
    internal bool OmitFirstMeasurement { get; init; }
    internal IReadOnlyList<int> OmitOnCalls { get; init; } = [];
    internal bool HasOutdatedEvidence { get; set; }
    internal int OutdatedEvidenceCalls { get; private set; }
    internal Action? OnMeasure { get; init; }
    internal TimeProvider? Clock { get; set; }
    internal Func<AgentDeckRevision, decimal>? MeasureValue { get; init; }

    /// <inheritdoc />
    public Task<bool> HasOutdatedEvidenceAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken)
    {
        OutdatedEvidenceCalls++;
        return Task.FromResult(HasOutdatedEvidence);
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken)
    {
        Calls++;
        OnMeasure?.Invoke();
        return Task.FromResult(Pair(state.RunSpec, baseline, candidate, goalIndexes,
            (OmitFirstMeasurement && Calls == 1) || OmitOnCalls.Contains(Calls),
            Clock?.GetUtcNow(), MeasureValue));
    }

    internal static IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Pair(
        AgentRunSpec spec, AgentDeckRevision baseline, AgentDeckRevision candidate, IReadOnlyList<int> indexes,
        bool omit = false, DateTimeOffset? observedAt = null, Func<AgentDeckRevision, decimal>? measureValue = null)
    {
        return new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
        {
            [baseline.RevisionId] = ForRevision(baseline, 1),
            [candidate.RevisionId] = ForRevision(candidate, 2)
        };

        IReadOnlyDictionary<int, AgentGoalMeasurement> ForRevision(AgentDeckRevision revision, decimal value) =>
            indexes.ToDictionary(index => index, index => omit
                ? new AgentGoalMeasurement { OmissionReason = Omission }
                : new AgentGoalMeasurement { Evidence = Evidence(spec, revision, index, measureValue?.Invoke(revision) ?? value, observedAt) });
    }

    internal static AgentEvidence<AgentGoalObservation> Evidence(
        AgentRunSpec spec, AgentDeckRevision revision, int index, decimal value, DateTimeOffset? observedAt = null) =>
        AgentGoalEvidenceEnvelope.Create(spec, revision, spec.Goals[index].Kind, new AgentGoalObservation { Value = value },
            "fixture-v1", observedAt ?? Now);
}
