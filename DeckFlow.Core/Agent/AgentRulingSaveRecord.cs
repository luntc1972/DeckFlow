namespace DeckFlow.Core.Agent;

/// <summary>Records one attempt to save a card ruling during a run.</summary>
/// <param name="SaveId">The store-assigned attempt id.</param>
/// <param name="CardId">The card's id.</param>
/// <param name="CardName">The card name used in the run.</param>
/// <param name="Scope">The decks to which the ruling applies.</param>
/// <param name="RolesAdded">The role keys to add.</param>
/// <param name="RolesRemoved">The role keys to remove.</param>
/// <param name="Reason">The supplied reason for the ruling.</param>
/// <param name="RecordedAt">When the store recorded the attempt.</param>
/// <param name="Outcome">The recorded outcome of the attempt.</param>
public sealed record AgentRulingSaveRecord(
    Guid SaveId,
    Guid CardId,
    string CardName,
    AgentRulingSaveScope Scope,
    IReadOnlyList<string> RolesAdded,
    IReadOnlyList<string> RolesRemoved,
    string Reason,
    DateTimeOffset RecordedAt,
    AgentRulingSaveOutcome Outcome)
{
    /// <summary>Compares save records, including role keys in order.</summary>
    // Why: Generated record equality compares role lists by reference.
    public bool Equals(AgentRulingSaveRecord? other) =>
        other is not null &&
        SaveId == other.SaveId &&
        CardId == other.CardId &&
        CardName == other.CardName &&
        Scope == other.Scope &&
        RolesAdded.SequenceEqual(other.RolesAdded, StringComparer.Ordinal) &&
        RolesRemoved.SequenceEqual(other.RolesRemoved, StringComparer.Ordinal) &&
        Reason == other.Reason &&
        RecordedAt == other.RecordedAt &&
        Outcome == other.Outcome;

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(SaveId, Outcome);
}
