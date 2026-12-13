namespace DeckFlow.Core.Agent;

/// <summary>Typed observations available for evaluating a deck revision.</summary>
public sealed record AgentRevisionEvidence
{
    /// <summary>Gets the goal observations keyed by their index in the sealed goals.</summary>
    public IReadOnlyDictionary<int, AgentEvidence<AgentGoalObservation>> Goals { get; init; } =
        new Dictionary<int, AgentEvidence<AgentGoalObservation>>();

    /// <summary>Gets the observed combo inventory used to verify protected packages.</summary>
    public AgentEvidence<AgentComboInventory>? Packages { get; init; }
}
