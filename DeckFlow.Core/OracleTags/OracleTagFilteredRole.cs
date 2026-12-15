namespace DeckFlow.Core.OracleTags;

/// <summary>A card-role removed by a filter before applying overrides.</summary>
/// <param name="OracleId">Scryfall oracle identifier.</param>
/// <param name="RoleKey">Role removed.</param>
/// <param name="Filter">Name of the predicate that removed the role.</param>
public sealed record OracleTagFilteredRole(Guid OracleId, string RoleKey, string Filter);
