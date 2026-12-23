namespace DeckFlow.Core.Knowledge;

/// <summary>Timestamp and exact queue ids of an apply operation.</summary>
public sealed record CardIdentityCollisionApplyReport(DateTime AppliedUtc, IReadOnlyList<long> DeckQueueIds);
