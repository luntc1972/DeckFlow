namespace DeckFlow.Core.Knowledge;

/// <summary>Current repair classification of a queue id from an apply report.</summary>
public sealed record CardIdentityCollisionOutcome(long DeckQueueId, string Classification);
