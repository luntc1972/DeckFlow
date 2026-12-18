using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal static class AgentGoalMeasurementOmissions
{
    internal static IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> Omit(
        Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> measurements,
        IEnumerable<int> indexes,
        Guid baselineRevisionId,
        Guid candidateRevisionId,
        string reason)
    {
        var omissions = indexes.ToDictionary(index => index, _ => new AgentGoalMeasurement { OmissionReason = reason });
        measurements[baselineRevisionId] = omissions;
        measurements[candidateRevisionId] = omissions;
        return measurements;
    }
}
