namespace DeckFlow.Core.OracleTags;

/// <summary>Builds the role index from tags and curated mappings.</summary>
public static class OracleTagRoleIndexBuilder
{
    /// <summary>Assigns roles through direct taggings and configured descendant closure.</summary>
    /// <exception cref="OracleTagMapException">A mapped tag or role cannot be resolved.</exception>
    /// <exception cref="FormatException">The input contains duplicate tag identifiers.</exception>
    public static OracleTagRoleIndex Build(
        IReadOnlyList<OracleTag> tags,
        OracleTagRoleMap map,
        IReadOnlyList<string> roleOrder,
        string generated,
        string sourceUpdatedAt)
    {
        var byId = new Dictionary<Guid, OracleTag>();
        foreach (var tag in tags)
        {
            if (!byId.TryAdd(tag.Id, tag))
            {
                throw new FormatException($"Duplicate oracle tag id {tag.Id:D}.");
            }
        }
        var missing = map.Entries.Where(entry => !byId.ContainsKey(entry.TagId))
            .Select(entry => $"{entry.TagId:D} ({entry.Slug})").ToArray();
        if (missing.Length > 0)
        {
            throw new OracleTagMapException($"Mapped tags not found: {string.Join(", ", missing)}.");
        }

        var knownRoles = roleOrder.ToHashSet(StringComparer.Ordinal);
        var unknownRoles = map.Entries.Select(entry => entry.RoleKey)
            .Where(role => !knownRoles.Contains(role)).Distinct(StringComparer.Ordinal).ToArray();
        if (unknownRoles.Length > 0)
        {
            throw new OracleTagMapException($"Unknown mapped roles: {string.Join(", ", unknownRoles)}.");
        }

        var denied = map.DenyTagIds.ToHashSet();
        var roles = new Dictionary<Guid, HashSet<string>>();
        foreach (var entry in map.Entries)
        {
            var pending = new Stack<Guid>();
            var visited = new HashSet<Guid>();
            pending.Push(entry.TagId);
            while (pending.TryPop(out var id))
            {
                if (!visited.Add(id) || !byId.TryGetValue(id, out var tag))
                {
                    continue;
                }

                if (!denied.Contains(id))
                {
                    foreach (var tagging in tag.Taggings)
                    {
                        if (!roles.TryGetValue(tagging.OracleId, out var assigned))
                        {
                            assigned = new HashSet<string>(StringComparer.Ordinal);
                            roles.Add(tagging.OracleId, assigned);
                        }

                        assigned.Add(entry.RoleKey);
                    }
                }

                if (entry.IncludeDescendants)
                {
                    foreach (var childId in tag.ChildIds)
                    {
                        pending.Push(childId);
                    }
                }
            }
        }

        var ordered = roles.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)roleOrder.Where(pair.Value.Contains).Distinct(StringComparer.Ordinal).ToArray());
        return new OracleTagRoleIndex(OracleTagRoleIndex.CurrentFormatVersion, generated, sourceUpdatedAt, map.Version, ordered);
    }
}
