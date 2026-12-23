namespace DeckFlow.Core.Knowledge;

/// <summary>Distinct deck counts for one key, board and skip reason.</summary>
public sealed record CardIdentityCollisionCount(string CardKey, string Board, long Eligible, long Pending, long Skipped, string? SkipReason);
