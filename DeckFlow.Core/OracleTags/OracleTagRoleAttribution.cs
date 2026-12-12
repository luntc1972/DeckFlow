namespace DeckFlow.Core.OracleTags;

/// <summary>Source tag IDs for each card and role. A null source represents a role override.</summary>
public sealed record OracleTagRoleAttribution(
    IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, IReadOnlyList<Guid?>>> Sources)
{
    /// <summary>Card-roles removed by filters before applying overrides.</summary>
    public IReadOnlyList<OracleTagFilteredRole> FilteredRoles { get; init; } = [];

    /// <summary>Oracle IDs with a filter-eligible role but no card facts.</summary>
    public IReadOnlySet<Guid> MissingCardFacts { get; init; } = new HashSet<Guid>();

    /// <summary>Projects the attribution into the shipped role index format.</summary>
    public OracleTagRoleIndex ToIndex(IReadOnlyList<string> roleOrder, string generated, string sourceUpdatedAt,
        int mapVersion)
    {
        var ordered = Sources.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)roleOrder.Where(pair.Value.ContainsKey).Distinct(StringComparer.Ordinal).ToArray());
        return new OracleTagRoleIndex(OracleTagRoleIndex.CurrentFormatVersion, generated, sourceUpdatedAt, mapVersion, ordered);
    }
}
