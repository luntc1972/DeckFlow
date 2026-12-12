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
        string sourceUpdatedAt,
        IReadOnlyDictionary<Guid, OracleTagCardFacts>? cardFacts = null) =>
        BuildAttribution(tags, map, roleOrder, cardFacts).ToIndex(roleOrder, generated, sourceUpdatedAt, map.Version);

    /// <summary>Collects each tag and role override that contributes to the projected index.</summary>
    public static OracleTagRoleAttribution BuildAttribution(
        IReadOnlyList<OracleTag> tags, OracleTagRoleMap map, IReadOnlyList<string> roleOrder,
        IReadOnlyDictionary<Guid, OracleTagCardFacts>? cardFacts = null)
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

        var missingExclusions = map.Entries.SelectMany(entry => entry.ExcludeTagIds)
            .Where(id => !byId.ContainsKey(id)).Distinct().ToArray();
        if (missingExclusions.Length > 0)
        {
            throw new OracleTagMapException($"Excluded tags not found: {string.Join(", ", missingExclusions)}.");
        }

        var knownRoles = roleOrder.ToHashSet(StringComparer.Ordinal);
        var unknownRoles = map.GetMappedRoles().Concat(map.RoleOverrides.SelectMany(item => item.Remove))
            .Where(role => !knownRoles.Contains(role)).Distinct(StringComparer.Ordinal).ToArray();
        if (unknownRoles.Length > 0)
        {
            throw new OracleTagMapException($"Unknown mapped roles: {string.Join(", ", unknownRoles)}.");
        }

        foreach (var filter in map.RoleFilters)
        {
            if (!knownRoles.Contains(filter.RoleKey))
            {
                throw new OracleTagMapException($"Unknown role '{filter.RoleKey}' for filter '{filter.Filter}'.");
            }

            var missingSources = filter.OnlyWhenSourcesWithin.Where(id => !byId.ContainsKey(id)).Distinct().ToArray();
            if (missingSources.Length > 0)
            {
                throw new OracleTagMapException(
                    $"Source tags for filter '{filter.Filter}' not found: {string.Join(", ", missingSources)}.");
            }
        }

        if (map.RoleFilters.Count > 0 && cardFacts is null)
        {
            throw new OracleTagMapException("Oracle card facts are required when the role map has filters.");
        }

        var denied = map.DenyTagIds.ToHashSet();
        var sources = new Dictionary<Guid, Dictionary<string, HashSet<Guid?>>>();

        void AddSource(Guid oracleId, string role, Guid? source)
        {
            if (!sources.TryGetValue(oracleId, out var roles))
            {
                roles = new Dictionary<string, HashSet<Guid?>>(StringComparer.Ordinal);
                sources.Add(oracleId, roles);
            }

            if (!roles.TryGetValue(role, out var tagsForRole))
            {
                tagsForRole = [];
                roles.Add(role, tagsForRole);
            }

            tagsForRole.Add(source);
        }
        foreach (var entry in map.Entries)
        {
            var excluded = entry.ExcludeTagIds.ToHashSet();
            var pending = new Stack<Guid>();
            var visited = new HashSet<Guid>();
            pending.Push(entry.TagId);
            while (pending.TryPop(out var id))
            {
                if (excluded.Contains(id) || !visited.Add(id) || !byId.TryGetValue(id, out var tag))
                {
                    continue;
                }

                if (!denied.Contains(id))
                {
                    foreach (var tagging in tag.Taggings)
                    {
                        AddSource(tagging.OracleId, entry.RoleKey, id);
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

        var filteredRoles = new List<OracleTagFilteredRole>();
        var missingCardFacts = new HashSet<Guid>();
        if (map.RoleFilters.Count > 0 && cardFacts is not null)
        {
            var filters = map.RoleFilters.Select(filter => (
                Rule: filter,
                AllowedTags: filter.OnlyWhenSourcesWithin.ToHashSet(),
                RemovesRole: OracleTagRolePredicates.Get(filter.Filter))).ToArray();
            foreach (var (oracleId, roles) in sources)
            {
                foreach (var (filter, allowedTags, removesRole) in filters)
                {
                    if (!roles.TryGetValue(filter.RoleKey, out var creditedTags) ||
                        (allowedTags.Count > 0 && !creditedTags.All(id => id is { } tagId && allowedTags.Contains(tagId))))
                    {
                        continue;
                    }

                    if (!cardFacts.TryGetValue(oracleId, out var facts))
                    {
                        missingCardFacts.Add(oracleId);
                    }
                    else if (removesRole(facts))
                    {
                        roles.Remove(filter.RoleKey);
                        filteredRoles.Add(new OracleTagFilteredRole(oracleId, filter.RoleKey, filter.Filter));
                    }
                }
            }

            foreach (var (oracleId, roles) in sources.Where(card => card.Value.Count == 0).ToArray())
            {
                sources.Remove(oracleId);
            }
        }

        var overridden = new HashSet<Guid>();
        foreach (var item in map.RoleOverrides)
        {
            if (!overridden.Add(item.OracleId))
            {
                throw new OracleTagMapException($"Duplicate role override for {item.OracleId:D}.");
            }

            if (item.Add.Intersect(item.Remove, StringComparer.Ordinal).Any())
            {
                throw new OracleTagMapException($"Role override for {item.OracleId:D} adds and removes the same role.");
            }

            if (sources.TryGetValue(item.OracleId, out var roles))
            {
                foreach (var role in item.Remove)
                {
                    roles.Remove(role);
                }

                if (roles.Count == 0)
                {
                    sources.Remove(item.OracleId);
                }
            }

            foreach (var role in item.Add)
            {
                AddSource(item.OracleId, role, null);
            }
        }

        return new OracleTagRoleAttribution(sources.ToDictionary(
            card => card.Key,
            card => (IReadOnlyDictionary<string, IReadOnlyList<Guid?>>)card.Value.ToDictionary(
                role => role.Key,
                role => (IReadOnlyList<Guid?>)role.Value.Order().ToArray(),
                StringComparer.Ordinal)))
        {
            FilteredRoles = filteredRoles,
            MissingCardFacts = missingCardFacts
        };
    }
}
