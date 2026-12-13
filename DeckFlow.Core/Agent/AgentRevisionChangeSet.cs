namespace DeckFlow.Core.Agent;

/// <summary>A bounded set of canonical card changes against a specific deck revision.</summary>
public sealed record AgentRevisionChangeSet
{
    /// <summary>Gets the exact revision to which the changes apply.</summary>
    public required Guid BaseRevisionId { get; init; }

    /// <summary>Gets the positive quantities to add by card and zone.</summary>
    public IReadOnlyList<AgentCardQuantity> Adds { get; init; } = [];

    /// <summary>Gets the positive quantities to remove by card and zone.</summary>
    public IReadOnlyList<AgentCardQuantity> Removes { get; init; } = [];

    /// <summary>Compares the baseline and both ordered change lists.</summary>
    public bool Equals(AgentRevisionChangeSet? other) =>
        other is not null &&
        BaseRevisionId == other.BaseRevisionId &&
        Adds.SequenceEqual(other.Adds) &&
        Removes.SequenceEqual(other.Removes);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(BaseRevisionId);
        hash.Add(Adds.Count);
        foreach (var card in Adds)
        {
            hash.Add(card);
        }

        hash.Add(Removes.Count);
        foreach (var card in Removes)
        {
            hash.Add(card);
        }

        return hash.ToHashCode();
    }
}
