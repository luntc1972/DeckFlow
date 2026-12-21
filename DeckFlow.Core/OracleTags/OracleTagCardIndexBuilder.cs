namespace DeckFlow.Core.OracleTags;

/// <summary>Builds a card-name index from Scryfall oracle taggings and their ancestors.</summary>
public static class OracleTagCardIndexBuilder
{
    // Why: root IDs stay stable when Scryfall renames a tag or changes its slug.
    private static readonly IReadOnlySet<Guid> NoiseRootIds = new HashSet<Guid>
    {
        new("1adda1a4-e23d-4212-a4da-58303a20e00c"), // cycle
        new("5a0a0531-5462-477d-add9-886148c4413f"), // card-names
        new("97dc6a1e-f6d5-46b6-afee-df9cd1c865c1"), // meme
        new("bc363109-3735-4d44-9b0c-cb2d3ed14e7f"), // un-design
        new("79bfc75b-78e1-46ba-9527-3ebaff284aad"), // draft-signpost
        new("a48e9cf5-08eb-466f-9ace-3a66c4c6c69a"), // type-errata
        new("aa1d20fe-4b9b-4f0f-ada7-db0df9ddaf2e"), // digital-only-mechanics
    };

    /// <summary>Builds the index and counts source tag definitions filtered as noise.</summary>
    public static OracleTagCardIndex Build(IReadOnlyList<OracleTag> tags,
        IReadOnlyDictionary<Guid, string> cardNames, DateTimeOffset generatedAtUtc,
        string sourceUpdatedAt, out int droppedTagCount)
    {
        var tagsById = new Dictionary<Guid, OracleTag>();
        foreach (var tag in tags)
        {
            if (!tagsById.TryAdd(tag.Id, tag))
                throw new FormatException($"Duplicate oracle tag ID: {tag.Id}.");
        }
        var childrenByParent = tags.SelectMany(tag => tag.ParentIds.Select(parent => (Parent: parent, Child: tag.Id)))
            .ToLookup(edge => edge.Parent, edge => edge.Child);
        var rootNoise = new HashSet<Guid>();
        var pending = new Stack<Guid>(NoiseRootIds);
        while (pending.TryPop(out var id))
        {
            if (!rootNoise.Add(id)) continue;
            foreach (var child in childrenByParent[id]) pending.Push(child);
        }

        var noise = tags.Where(tag => rootNoise.Contains(tag.Id)
                || tag.Slug.StartsWith("cycle-", StringComparison.OrdinalIgnoreCase))
            .Select(tag => tag.Id).ToHashSet();
        droppedTagCount = noise.Count;

        var cards = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (noise.Contains(tag.Id)) continue;
            var names = tag.Taggings.Select(tagging => cardNames.GetValueOrDefault(tagging.OracleId))
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length == 0) continue;

            var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visited = new HashSet<Guid>();
            pending.Push(tag.Id);
            while (pending.TryPop(out var ancestorId))
            {
                if (!visited.Add(ancestorId) || !tagsById.TryGetValue(ancestorId, out var ancestor)) continue;
                if (!noise.Contains(ancestorId))
                {
                    var label = OracleTagName.NormalizeTagName(ancestor.Label ?? ancestor.Slug);
                    if (label.Length > 0) labels.Add(label);
                }
                foreach (var parent in ancestor.ParentIds) pending.Push(parent);
            }

            if (labels.Count == 0) continue;
            foreach (var name in names)
            {
                if (!cards.TryGetValue(name, out var cardTags))
                {
                    cardTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    cards.Add(name, cardTags);
                }
                cardTags.UnionWith(labels);
            }
        }

        return new OracleTagCardIndex(cards.ToDictionary(card => card.Key,
            card => OracleTagCardIndex.SortTags(card.Value), StringComparer.OrdinalIgnoreCase),
            generatedAtUtc, sourceUpdatedAt);
    }
}
