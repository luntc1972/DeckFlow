namespace DeckFlow.Core.OracleTags;

/// <summary>A named card-data predicate that can remove a role credited by oracle tags.</summary>
/// <param name="RoleKey">Role the filter can remove.</param>
/// <param name="Filter">Name of the removal predicate.</param>
/// <param name="OnlyWhenSourcesWithin">Allowed crediting tags. Empty means any source.</param>
/// <param name="Reason">Reason for applying the filter.</param>
public sealed record OracleTagRoleFilter(
    string RoleKey, string Filter, IReadOnlyList<Guid> OnlyWhenSourcesWithin, string Reason);
