using System.Globalization;
using System.Text.RegularExpressions;
using DeckFlow.Core.Filtering;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Manabase;
using DeckFlow.Web.Services.Scryfall;

namespace DeckFlow.Web.Services.Discovery;

/// <summary>Combines Scryfall search hits with Cut Lab roles and harvested commander evidence.</summary>
public sealed class CardDiscoveryService(
    ICardDiscoveryProvider provider,
    IScryfallCardResolver resolver,
    IDeckEntryLoader deckLoader,
    ICategoryKnowledgeReader knowledgeReader) : ICardDiscoveryService
{
    /// <inheritdoc />
    public async Task<CardDiscoveryResult> DiscoverAsync(CardDiscoveryRequest request, CancellationToken cancellationToken = default)
    {
        Validate(request);

        IReadOnlyList<string> commanderNames = request.CommanderNames;
        var owned = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(request.DeckSource))
        {
            var deck = await deckLoader.LoadFromSourceAsync(request.DeckSource, UnrecognizedPasteBehavior.ThrowNotRecognized, cancellationToken);
            commanderNames = deck.Entries.Where(entry => entry.Board == "commander").Select(entry => entry.Name).ToArray();
            ValidateCommanders(commanderNames);

            foreach (var entry in deck.Entries.Where(entry => entry.Board is not ("maybeboard" or "sideboard")))
            {
                owned.UnionWith(OracleIdentity.Aliases(entry.Name));
            }
        }

        foreach (var name in commanderNames.Concat(request.Exclude))
        {
            owned.UnionWith(OracleIdentity.Aliases(name));
        }

        var commanderCards = await resolver.SearchFallbackCardsAsync(commanderNames, cancellationToken);
        var identities = new List<IReadOnlyList<string>?>();
        var resolvedNames = new List<string>();
        var uniqueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in commanderNames)
        {
            var aliases = OracleIdentity.Aliases(name);
            var card = commanderCards?.FirstOrDefault(card => aliases.Overlaps(CardAliases(card)));
            if (card is null || card.ColorIdentity is null)
            {
                throw new CardDiscoveryInputException($"Could not resolve commander or color identity for {name}.");
            }

            if (!uniqueNames.Add(card.Name))
            {
                throw new CardDiscoveryInputException($"Duplicate commander: {card.Name}");
            }

            resolvedNames.Add(card.Name);
            identities.Add(card.ColorIdentity);
        }

        commanderNames = resolvedNames;
        var identity = CommanderColorIdentity.Union(identities)
            ?? throw new CardDiscoveryInputException("Could not determine commander color identity.");

        var query = new DiscoveryQuery(identity, request.RoleKey, request.MinManaValue, request.MaxManaValue,
            request.TypeLine, request.OracleText);
        string scryfallQuery = DiscoveryQueryBuilder.Build(query);
        var search = await provider.SearchAsync(query, cancellationToken);
        var warnings = new List<string>();
        var rows = new List<CategoryKnowledgeRow>();
        foreach (var name in commanderNames)
        {
            var commanderRows = await knowledgeReader.GetCategoryRowsForCommanderAsync(name, cancellationToken);
            if (commanderRows.Count == 0)
            {
                warnings.Add($"no harvested category evidence for {name}");
            }

            rows.AddRange(commanderRows);
        }

        if (commanderNames.Count == 2)
        {
            warnings.Add("partner evidence is pooled from single-commander harvests, not pair-specific");
        }

        var rowsByAlias = rows.SelectMany((row, index) => OracleIdentity.Aliases(row.CardName)
            .Select(alias => (Alias: alias, Index: index))).ToLookup(match => match.Alias, match => match.Index);
        var excludedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var candidates = new List<DiscoveryCandidate>();
        var mode = CutLabRoleAssigner.ResolveMode(request.PlayExperience);
        var colors = new HashSet<string>(identity, StringComparer.Ordinal);

        foreach (var card in search.Cards)
        {
            string? reason = ExclusionReason(card, owned, colors, request);
            if (reason is not null)
            {
                CountExclusion(excludedCounts, reason);
                continue;
            }

            var cardRows = CardAliases(card).SelectMany(alias => rowsByAlias[alias])
                .Distinct().Select(index => rows[index]).ToArray();
            var categories = cardRows.Select(row => row.Category).Distinct(StringComparer.Ordinal)
                .OrderBy(category => category, StringComparer.Ordinal).ToArray();
            var fact = ScryfallCardFactMapper.ToCardFact(ScryfallCardDataMapper.ToCardData(card), 1);
            var roles = CutLabRoleAssigner.AssignRoles(fact, categories, mode);
            if (!roles.Contains(request.RoleKey, StringComparer.Ordinal))
            {
                CountExclusion(excludedCounts, "role-mismatch");
                continue;
            }

            int observations = cardRows.Sum(row => row.Count);
            int maxDeckCount = cardRows.Length == 0 ? 0 : cardRows.Max(row => row.DeckCount);
            var evidence = BuildEvidence(request.RoleKey, categories, observations);
            candidates.Add(new DiscoveryCandidate(card.Name, card.OracleId, card.Id, card.Cmc, card.TypeLine,
                card.OracleText, card.ColorIdentity!, card.Legalities!["commander"], roles, evidence,
                observations, maxDeckCount, categories));
        }

        // A printing is selected independently of provider order before comparing different cards.
        var ranked = candidates
            .GroupBy(candidate => OracleIdentity.DedupeKey(candidate.OracleId, candidate.Name), StringComparer.Ordinal)
            .Select(group => group.OrderBy(candidate => candidate.ScryfallId is null)
                .ThenBy(candidate => candidate.ScryfallId, StringComparer.Ordinal).First())
            .OrderByDescending(candidate => candidate.CommanderObservationCount)
            .ThenByDescending(candidate => candidate.MaxCategoryDeckCount)
            .ThenByDescending(candidate => candidate.Evidence.Count)
            .ThenBy(candidate => candidate.ManaValue)
            .ThenBy(candidate => candidate.Name, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.ScryfallId, StringComparer.Ordinal)
            .Take(request.Limit)
            .ToArray();

        if (search.Truncated)
        {
            warnings.Add($"search stopped at {DiscoveryLimits.MaxPages} pages; results are not exhaustive");
        }

        return new CardDiscoveryResult(commanderNames, identity, request.RoleKey, scryfallQuery, ranked,
            search.Cards.Count, excludedCounts, search.Truncated, warnings);
    }

    private static void Validate(CardDiscoveryRequest request)
    {
        if (!DiscoveryRoles.All.Contains(request.RoleKey, StringComparer.Ordinal))
        {
            throw new CardDiscoveryInputException($"Unknown discovery role: {request.RoleKey}.");
        }

        bool hasCommanders = request.CommanderNames.Count > 0;
        bool hasDeck = !string.IsNullOrWhiteSpace(request.DeckSource);
        if (!hasCommanders && !hasDeck)
        {
            throw new CardDiscoveryInputException("Specify commander names or a deck source.");
        }

        if (hasCommanders && hasDeck)
        {
            throw new CardDiscoveryInputException("Specify either commander names or a deck source, not both.");
        }

        if (hasCommanders)
        {
            ValidateCommanders(request.CommanderNames);
        }

        if (request.Limit is < 1 or > DiscoveryLimits.MaxLimit)
        {
            throw new CardDiscoveryInputException($"Limit must be between 1 and {DiscoveryLimits.MaxLimit}.");
        }

        if (request.MinManaValue is < 0 || request.MaxManaValue is < 0 || request.MinManaValue > request.MaxManaValue
            || (request.MinManaValue is double min && !double.IsFinite(min))
            || (request.MaxManaValue is double max && !double.IsFinite(max)))
        {
            throw new CardDiscoveryInputException("Mana value bounds must be finite, nonnegative, and in ascending order.");
        }

        if (request.TypeLine is not null && !Regex.IsMatch(request.TypeLine, @"\A[A-Za-z-]+\z"))
        {
            throw new CardDiscoveryInputException("Invalid type line.");
        }

        if (request.OracleText is not null && (string.IsNullOrWhiteSpace(request.OracleText) || request.OracleText.Contains('"') || request.OracleText.Contains('\\')))
        {
            throw new CardDiscoveryInputException("Invalid oracle text.");
        }
    }

    private static void ValidateCommanders(IReadOnlyList<string> commanderNames)
    {
        if (commanderNames.Count is < 1 or > DiscoveryLimits.MaxCommanders)
        {
            throw new CardDiscoveryInputException($"Expected 1 to {DiscoveryLimits.MaxCommanders} commanders.");
        }

        if (commanderNames.Any(string.IsNullOrWhiteSpace))
        {
            throw new CardDiscoveryInputException("Commander names must not be blank.");
        }
    }

    private static IReadOnlySet<string> CardAliases(ScryfallCard card)
        => OracleIdentity.Aliases(card.Name, card.CardFaces?.Select(face => face.Name));

    private static string? ExclusionReason(
        ScryfallCard card, HashSet<string> owned, HashSet<string> colors, CardDiscoveryRequest request)
    {
        if (owned.Overlaps(CardAliases(card)))
        {
            return "owned";
        }

        if (card.Legalities is null || !card.Legalities.TryGetValue("commander", out string? legality) || legality != "legal")
        {
            return "not-legal";
        }

        if (card.ColorIdentity is null)
        {
            return "no-color-identity";
        }

        if (!colors.IsSupersetOf(card.ColorIdentity))
        {
            return "off-color";
        }

        if (card.Layout == "reversible_card")
        {
            return "no-mana-value";
        }

        if (card.Cmc < request.MinManaValue || card.Cmc > request.MaxManaValue)
        {
            return "mana-value";
        }

        if (!string.Equals(request.TypeLine, "land", StringComparison.OrdinalIgnoreCase) && CutLabLockRules.IsLand(card.TypeLine))
        {
            return "land";
        }

        if (request.TypeLine is not null && !card.TypeLine.Contains(request.TypeLine, StringComparison.OrdinalIgnoreCase))
        {
            return "type";
        }

        return null;
    }

    private static void CountExclusion(Dictionary<string, int> counts, string reason)
        => counts[reason] = counts.GetValueOrDefault(reason) + 1;

    private static IReadOnlyList<string> BuildEvidence(string role, IReadOnlyList<string> categories, int observations)
    {
        var evidence = new List<string>();
        if (DiscoveryQueryBuilder.RoleTags.TryGetValue(role, out var tag))
        {
            // Preserve the alternative query clause without claiming which individual tag matched.
            evidence.Add("scryfall-otag:" + tag.Replace("otag:", "", StringComparison.Ordinal));
        }

        evidence.Add("classifier:" + role);
        evidence.AddRange(categories.Select(category => "commander-category:" + category));
        if (observations > 0)
        {
            evidence.Add("commander-observations:" + observations.ToString(CultureInfo.InvariantCulture));
        }

        return evidence;
    }
}
