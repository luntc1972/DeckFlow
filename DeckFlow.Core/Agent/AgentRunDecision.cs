namespace DeckFlow.Core.Agent;

/// <summary>An immutable transition recorded in a run's decision log.</summary>
public sealed record AgentRunDecision
{
    /// <summary>Gets the operation that recorded this decision.</summary>
    public required AgentOperation Operation { get; init; }

    /// <summary>Gets the revision applied, rejected, rolled back from, or finalized.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the current revision after the decision was recorded.</summary>
    public required Guid CurrentRevisionId { get; init; }

    /// <summary>Gets the time the decision was recorded.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Gets the rationale recorded for the transition.</summary>
    public string? Rationale { get; init; }

    /// <summary>Gets the error code when the store itself recorded a rejection.</summary>
    public AgentErrorCode? RefusalCode { get; init; }

    /// <summary>Gets the hashes of immutable evidence used in the decision.</summary>
    public IReadOnlyList<string> EvidenceHashes { get; init; } = [];

    /// <summary>Compares the transition and its ordered evidence hashes.</summary>
    public bool Equals(AgentRunDecision? other) =>
        other is not null &&
        Operation == other.Operation &&
        RevisionId == other.RevisionId &&
        CurrentRevisionId == other.CurrentRevisionId &&
        RecordedAt == other.RecordedAt &&
        Rationale == other.Rationale &&
        RefusalCode == other.RefusalCode &&
        EvidenceHashes.SequenceEqual(other.EvidenceHashes, StringComparer.Ordinal);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Operation);
        hash.Add(RevisionId);
        hash.Add(CurrentRevisionId);
        hash.Add(RecordedAt);
        hash.Add(Rationale);
        hash.Add(RefusalCode);
        foreach (var evidenceHash in EvidenceHashes)
        {
            hash.Add(evidenceHash, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}
