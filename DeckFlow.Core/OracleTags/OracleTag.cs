namespace DeckFlow.Core.OracleTags;

/// <summary>A tag and its direct relationships and taggings.</summary>
/// <param name="Id">Stable tag identifier.</param>
/// <param name="Slug">Informational tag slug.</param>
/// <param name="ParentIds">Identifiers of direct parents.</param>
/// <param name="ChildIds">Identifiers of direct children.</param>
/// <param name="Taggings">Direct card taggings.</param>
public sealed record OracleTag(
    Guid Id,
    string Slug,
    IReadOnlyList<Guid> ParentIds,
    IReadOnlyList<Guid> ChildIds,
    IReadOnlyList<OracleTagging> Taggings)
{
    /// <summary>The display label supplied by Scryfall, when present.</summary>
    public string? Label { get; init; }
}
