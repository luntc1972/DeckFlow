namespace DeckFlow.Core.Agent;

/// <summary>Typed observations available for evaluating a deck revision.</summary>
public sealed record AgentRevisionEvidence
{
    /// <summary>Gets the goal observations keyed by their index in the sealed goals.</summary>
    public IReadOnlyDictionary<int, AgentEvidence<AgentGoalObservation>> Goals { get; init; } =
        new Dictionary<int, AgentEvidence<AgentGoalObservation>>();

    /// <summary>Gets the observed combo inventory used to verify protected packages.</summary>
    public AgentEvidence<AgentComboInventory>? Packages { get; init; }

    /// <summary>Compares package evidence and goal evidence by goal index.</summary>
    public bool Equals(AgentRevisionEvidence? other) =>
        other is not null &&
        Packages == other.Packages &&
        Goals.OrderBy(goal => goal.Key).SequenceEqual(other.Goals.OrderBy(goal => goal.Key));

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Packages);
        foreach (var goal in Goals.OrderBy(goal => goal.Key))
        {
            hash.Add(goal);
        }

        return hash.ToHashCode();
    }
}
