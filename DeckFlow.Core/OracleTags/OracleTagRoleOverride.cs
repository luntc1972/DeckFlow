namespace DeckFlow.Core.OracleTags;

/// <summary>Explicit role additions and removals for an oracle card.</summary>
public sealed record OracleTagRoleOverride(
    Guid OracleId, string Name, IReadOnlyList<string> Add, IReadOnlyList<string> Remove, string Reason);
