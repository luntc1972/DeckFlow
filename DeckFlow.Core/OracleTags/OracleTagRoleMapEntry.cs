namespace DeckFlow.Core.OracleTags;

/// <summary>Maps one stable tag identifier to a role.</summary>
/// <param name="TagId">Stable tag identifier.</param>
/// <param name="Slug">Informational tag slug.</param>
/// <param name="RoleKey">Role to assign.</param>
/// <param name="IncludeDescendants">Whether to include descendant taggings.</param>
public sealed record OracleTagRoleMapEntry(Guid TagId, string Slug, string RoleKey, bool IncludeDescendants)
{
    /// <summary>Tag IDs whose branches are skipped for this entry.</summary>
    public IReadOnlyList<Guid> ExcludeTagIds { get; init; } = [];
}
