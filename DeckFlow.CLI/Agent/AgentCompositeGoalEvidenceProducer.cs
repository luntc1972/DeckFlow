using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCompositeGoalEvidenceProducer(
    AgentRoleCountGoalProducer roleCount,
    AgentCastabilityGoalProducer castability,
    Func<HttpMessageHandler>? transportHandlerFactory = null) : IAgentGoalEvidenceProducer
{
    /// <inheritdoc />
    public IReadOnlyList<AgentGoalKind> GoalKinds { get; init; } = [AgentGoalKind.RoleCount, AgentGoalKind.Castability];

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken = default)
    {
        var budget = new AgentObservationRequestBudget(transportHandlerFactory, AgentCostTable.MaxDeckToolNestedRequests);
        var casts = await castability.MeasureAsync(state, baseline, candidate, goalIndexes, budget, cancellationToken);
        if (budget.Exceeded)
        {
            return OmitForRequestCap();
        }

        var roles = await roleCount.MeasureAsync(state, baseline, candidate, goalIndexes, budget, cancellationToken);
        if (budget.Exceeded)
        {
            return OmitForRequestCap();
        }

        return roles.Concat(casts).GroupBy(pair => pair.Key).ToDictionary(group => group.Key,
            IReadOnlyDictionary<int, AgentGoalMeasurement> (group) =>
                group.SelectMany(pair => pair.Value).ToDictionary(pair => pair.Key, pair => pair.Value));

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> OmitForRequestCap()
        {
            var omissions = goalIndexes.Where(index => GoalKinds.Contains(state.RunSpec.Goals[index].Kind))
                .ToDictionary(index => index, _ => new AgentGoalMeasurement { OmissionReason = "Observation request cap exceeded." });
            return new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
            {
                [baseline.RevisionId] = omissions,
                [candidate.RevisionId] = omissions
            };
        }
    }
}
