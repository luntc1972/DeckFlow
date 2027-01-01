using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentCompositeGoalEvidenceProducer(
    AgentRoleCountGoalProducer roleCount,
    AgentCastabilityGoalProducer castability,
    AgentBracketGoalProducer bracket,
    Func<HttpMessageHandler>? transportHandlerFactory = null) : IAgentGoalEvidenceProducer
{
    /// <inheritdoc />
    public IReadOnlyList<AgentGoalKind> GoalKinds { get; init; } = [AgentGoalKind.RoleCount, AgentGoalKind.Castability, AgentGoalKind.Bracket];

    /// <inheritdoc />
    public Task<bool> HasOutdatedEvidenceAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken) =>
        // Why: Only role counts read deck rulings.
        roleCount.HasOutdatedEvidenceAsync(state, baseline, candidate, goalIndexes, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
        AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IReadOnlyList<int> goalIndexes, CancellationToken cancellationToken = default)
    {
        var budget = new AgentObservationRequestBudget(transportHandlerFactory, AgentCostTable.MaxDeckToolNestedRequests);
        var casts = await castability.MeasureAsync(state, baseline, candidate, goalIndexes, budget, cancellationToken);
        var sharedMeasurements = casts.AsEnumerable();
        if (!budget.Exceeded)
        {
            var roles = await roleCount.MeasureAsync(state, baseline, candidate, goalIndexes, budget, cancellationToken);
            sharedMeasurements = sharedMeasurements.Concat(roles);
        }

        if (budget.Exceeded)
        {
            sharedMeasurements = OmitForRequestCap();
        }

        // Why: Bracket classification has its own allowance so either cap can be reached independently.
        var bracketBudget = new AgentObservationRequestBudget(transportHandlerFactory, AgentCostTable.MaxDeckToolNestedRequests);
        var brackets = await bracket.MeasureAsync(state, baseline, candidate, goalIndexes, bracketBudget, cancellationToken);

        return sharedMeasurements.Concat(brackets).GroupBy(pair => pair.Key).ToDictionary(group => group.Key,
            IReadOnlyDictionary<int, AgentGoalMeasurement> (group) =>
                group.SelectMany(pair => pair.Value).ToDictionary(pair => pair.Key, pair => pair.Value));

        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> OmitForRequestCap()
        {
            var omissions = goalIndexes.Where(index => state.RunSpec.Goals[index].Kind is AgentGoalKind.RoleCount or AgentGoalKind.Castability)
                .ToDictionary(index => index, _ => new AgentGoalMeasurement { OmissionReason = "Observation request cap exceeded." });
            return new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>
            {
                [baseline.RevisionId] = omissions,
                [candidate.RevisionId] = omissions
            };
        }
    }
}
