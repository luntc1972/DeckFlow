using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.CLI;

/// <summary>Provides category loading and role assignment for role-floor research cards.</summary>
internal static class RoleFloorCardClassifier
{
    /// <summary>Loads the pooled community tags used by Cut Lab and requires at least one tagged card.</summary>
    internal static async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> LoadCategoriesAsync(
        CategoryKnowledgeRepository repository,
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default)
    {
        var categoriesByName = new Dictionary<string, IReadOnlyList<string>>(CutLabCardNames.Comparer);
        foreach (string[] batch in cardNames.Chunk(2_000))
        {
            IReadOnlyDictionary<string, IReadOnlyList<string>> categories = await repository
                .GetCategoriesForNamesAsync(batch, CategoryLookupOptions.CutLabMeaningful, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            foreach (var (name, tags) in categories)
            {
                categoriesByName[CutLabCardNames.Normalize(name)] = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }

        int taggedCardCount = categoriesByName.Values.Count(tags => tags.Count > 0);
        Console.WriteLine(FormattableString.Invariant($"Cards with community tags: {taggedCardCount:N0}"));
        if (taggedCardCount == 0)
        {
            throw new InvalidOperationException("Community tag lookup returned no tags for any card.");
        }

        return categoriesByName;
    }

    /// <summary>Assigns roles using the production role assigner and pooled community tags.</summary>
    internal static IReadOnlyList<string> Classify(
        string cardName,
        ScryfallCardData card,
        IReadOnlyDictionary<string, IReadOnlyList<string>> categoriesByName,
        ManabaseMode mode)
    {
        var fact = ScryfallCardFactMapper.ToCardFact(card, quantity: 1, isCommander: false);
        return CutLabRoleAssigner.AssignRoles(
            fact, categoriesByName.GetValueOrDefault(CutLabCardNames.Normalize(cardName)) ?? [], mode);
    }
}
