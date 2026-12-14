namespace DeckFlow.Core.Agent;

internal sealed record AgentAnalyzeStoredEvidence(
    IReadOnlyDictionary<Guid, Dictionary<int, AgentEvidence<AgentGoalObservation>>> Goals,
    IReadOnlyDictionary<Guid, AgentEvidence<AgentComboInventory>> Packages,
    IReadOnlyDictionary<Guid, AgentEvidence<AgentGoldfishResult>> Goldfish)
{
    internal AgentRevisionEvidence ForRevision(Guid revisionId) => new()
    {
        Goals = Goals.GetValueOrDefault(revisionId) ?? new Dictionary<int, AgentEvidence<AgentGoalObservation>>(),
        Packages = Packages.GetValueOrDefault(revisionId)
    };
}
