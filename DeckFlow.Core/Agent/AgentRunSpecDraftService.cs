using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Agent;

/// <summary>Drafts an agent run specification from a deck source without opening a run.</summary>
public sealed class AgentRunSpecDraftService
{
    /// <summary>The tool parameter that bounds analysis lineage depth.</summary>
    public const string AnalyzeMaxLineageDepth = AgentToolSettings.AnalyzeMaxLineageDepth;

    /// <summary>The lineage depth written into a drafted specification.</summary>
    public const string DefaultLineageDepth = "4";

    private const string Commander = "commander";
    private const string Mainboard = "mainboard";

    // The cap bounds search calls. Stopping at the first failure keeps outages short
    // and avoids searching further names after a failure such as a rate-limit reply.
    private const int MaxFallbackSearches = 20;

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly IScryfallRestClientFactory _scryfallRestClientFactory;
    private readonly ResiliencePipelineProvider<string> _pipelineProvider;
    private readonly IScryfallCollectionNameCache _collectionCardCache;

    /// <summary>Initializes the service with its deck, Scryfall and resilience dependencies.</summary>
    public AgentRunSpecDraftService(
        IDeckEntryLoader deckEntryLoader,
        IScryfallRestClientFactory scryfallRestClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        IScryfallCollectionNameCache collectionCardCache)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(scryfallRestClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        _deckEntryLoader = deckEntryLoader;
        _scryfallRestClientFactory = scryfallRestClientFactory;
        _pipelineProvider = pipelineProvider;
        _collectionCardCache = collectionCardCache ?? throw new ArgumentNullException(nameof(collectionCardCache));
    }

    /// <summary>Loads the deck, resolves canonical identities and builds the draft specification.</summary>
    /// <param name="source">The deck URL when <paramref name="isUrl"/> is true; otherwise pasted deck text.</param>
    /// <param name="isUrl">Whether <paramref name="source"/> is a deck URL.</param>
    /// <param name="featureFlags">Feature flags to seal into the drafted tool settings.</param>
    /// <param name="cancellationToken">Cancels loading and Scryfall resolution.</param>
    public async Task<AgentRunSpecDraftResult> DraftAsync(
        string source,
        bool isUrl,
        IReadOnlyDictionary<string, bool> featureFlags,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var loaded = await _deckEntryLoader.LoadFromSourceAsync(source, cancellationToken: cancellationToken);
        var sourceUri = isUrl ? new Uri(source) : null;
        var boardKinds = BoardKinds(sourceUri);
        var entries = loaded.Entries.Where(entry => entry.Board is Commander or Mainboard
            || boardKinds.Any(board => board.Zone == entry.Board)).ToArray();
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(loaded.FallbackNotice))
        {
            warnings.Add(loaded.FallbackNotice);
        }

        if (sourceUri is not null && DeckSourceHost.IsArchidekt(sourceUri))
        {
            var omitted = loaded.Entries.Where(entry => entry.Board == "sideboard").Sum(entry => (long)entry.Quantity);
            if (omitted > 0)
            {
                warnings.Add($"Omitted {omitted} Archidekt sideboard cards because only Maybeboard is supported.");
            }
        }

        var (ids, canonicalCards, resolvedCards) = await ResolveAsync(entries, warnings, cancellationToken);
        var unresolvedDeck = new List<string>();
        foreach (var group in entries.GroupBy(entry => DraftNameKey(entry.Name)))
        {
            if (ids.ContainsKey(group.Key))
            {
                continue;
            }

            var name = group.First().Name;
            if (group.Any(entry => entry.Board is Commander or Mainboard))
            {
                unresolvedDeck.Add(name);
            }
            else
            {
                warnings.Add($"Unresolved board card omitted: {name}");
            }
        }

        if (unresolvedDeck.Count > 0)
        {
            return new AgentRunSpecDraftResult(null, warnings, $"Unresolved initial deck cards: {string.Join(", ", unresolvedDeck)}")
            {
                ErrorCode = "unresolved-cards",
                UnresolvedCards = unresolvedDeck
            };
        }

        var initialDeck = entries.Where(entry => entry.Board is Commander or Mainboard)
            .GroupBy(entry => (Id: ids[DraftNameKey(entry.Name)],
                Zone: entry.Board == Commander ? AgentZone.CommandZone : AgentZone.MainDeck))
            .Select(group => new AgentCardQuantity
            {
                CardId = group.Key.Id,
                Zone = group.Key.Zone,
                Quantity = group.Sum(entry => entry.Quantity)
            }).ToArray();
        var commanders = initialDeck.Where(entry => entry.Zone == AgentZone.CommandZone)
            .Select((entry, index) => new AgentCommanderSlot { CardId = entry.CardId, Slot = index + 1 }).ToArray();
        var invalidCommanderCount = commanders.Length is < 1 or > 2;
        if (invalidCommanderCount || initialDeck.Any(entry => entry.Quantity <= 0))
        {
            return new AgentRunSpecDraftResult(null, warnings,
                "The initial deck needs one or two distinct commanders and positive card quantities.")
            {
                ErrorCode = invalidCommanderCount ? "invalid-deck" : null
            };
        }

        var boards = BuildBoards(entries, boardKinds, ids, commanders, warnings);
        if (boards.Count == 0)
        {
            warnings.Add(loaded.IncludedBoardsUnavailable
                ? "No candidate boards: the fallback import did not provide boards."
                : entries.Any(entry => entry.Board is not (Commander or Mainboard))
                    ? "No candidate boards: no board cards remained after filtering."
                    : "No candidate boards: the deck source supplied no candidate board entries.");
        }

        var spec = new AgentCommandRunSpec
        {
            SchemaVersion = 1,
            Mode = AgentMode.Analyze,
            KnowledgeSource = AgentProvider.Local,
            ToolSettings = new()
            {
                FeatureFlags = featureFlags,
                Parameters = new Dictionary<string, string> { [AnalyzeMaxLineageDepth] = DefaultLineageDepth }
            },
            Commanders = commanders,
            InitialDeck = initialDeck,
            CanonicalCards = canonicalCards,
            CandidateBoards = boards.Count > 0 ? boards : null,
        };
        var mainDeckQuantities = initialDeck.Where(entry => entry.Zone == AgentZone.MainDeck)
            .ToDictionary(entry => entry.CardId, entry => entry.Quantity);
        var commanderIds = commanders.Select(slot => slot.CardId).ToHashSet();
        var candidateIds = boards.SelectMany(board => board.CardIds).ToHashSet();
        var legalityCards = entries.Where(entry => ids.ContainsKey(DraftNameKey(entry.Name)))
            .Select(entry => ids[DraftNameKey(entry.Name)]).Distinct()
            .Where(id => commanderIds.Contains(id) || mainDeckQuantities.ContainsKey(id) || candidateIds.Contains(id))
            .Select(id => (resolvedCards[id], mainDeckQuantities.GetValueOrDefault(id), commanderIds.Contains(id)))
            .ToArray();
        return new AgentRunSpecDraftResult(spec, warnings, null)
        {
            LegalityWarnings = AgentDraftLegality.Evaluate(legalityCards, initialDeck.Sum(entry => (long)entry.Quantity))
        };
    }

    private async Task<(Dictionary<string, Guid> Ids, Dictionary<Guid, AgentCommandRunSpec.CardIdentity> Cards,
        Dictionary<Guid, ScryfallCard> ResolvedCards)> ResolveAsync(
        IReadOnlyList<DeckEntry> entries, List<string> warnings, CancellationToken cancellationToken = default)
    {
        var distinct = entries.GroupBy(entry => DraftNameKey(entry.Name))
            .Select(group => group.FirstOrDefault(entry => PrintingKey(entry) is not null) ?? group.First()).ToArray();
        using var client = _scryfallRestClientFactory.Create();
        var pipeline = _pipelineProvider.GetPipeline<RestResponse>("scryfall");
        var resolved = await ScryfallCollectionResolver.ResolveCardsAsync(distinct, (request, token) =>
            ScryfallThrottle.ExecuteAsync(ScryfallEndpoint.Collection,
                ct => pipeline.ExecuteAsync(
                    async pollyCt => await client.ExecuteAsync<ScryfallCollectionResponse>(request, pollyCt), ct).AsTask(), token),
            "agent run-spec drafting", cancellationToken);
        var cardsByPrinting = resolved.ToLookup(card => ScryfallCardNameIndex.PrintingKey(card.SetCode, card.CollectorNumber));
        var cardsByName = resolved.ToLookup(card => CardNormalizer.Normalize(card.Name));
        var cardsByFoldedName = resolved.ToLookup(card => CardNormalizer.Normalize(AccentFold.Fold(card.Name)));
        IScryfallCardResolver resolver = new ScryfallCardResolver(
            _scryfallRestClientFactory, _pipelineProvider, _collectionCardCache, restClientOverride: client);
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var canonicalIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var cards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>();
        var resolvedCards = new Dictionary<Guid, ScryfallCard>();
        var fallbackSearches = 0;
        var searchFailed = false;
        foreach (var entry in distinct)
        {
            var sourceName = DraftNameKey(entry.Name);
            var frontName = CardNormalizer.Normalize(entry.Name);
            var hasSpacedFaces = sourceName != frontName;
            var foldedName = FoldName(entry.Name);
            var card = (PrintingKey(entry) is { } printing
                    ? cardsByPrinting[printing].FirstOrDefault(candidate => !hasSpacedFaces || FoldName(candidate.Name) == foldedName)
                    : null)
                ?? cardsByName[frontName].FirstOrDefault(candidate => !hasSpacedFaces || DraftNameKey(candidate.Name) == sourceName);
            if (card is null)
            {
                var matches = cardsByFoldedName[CardNormalizer.Normalize(AccentFold.Fold(entry.Name))]
                    .Where(candidate => !hasSpacedFaces || FoldName(candidate.Name) == foldedName)
                    .DistinctBy(candidate => Guid.TryParse(candidate.Id, out var candidateId) && candidateId != Guid.Empty
                        ? candidateId.ToString()
                        : DraftNameKey(candidate.Name))
                    .Take(2).ToArray();
                if (matches.Length > 1)
                {
                    continue;
                }

                card = matches.FirstOrDefault();
                if (card is null && !searchFailed && fallbackSearches < MaxFallbackSearches)
                {
                    fallbackSearches++;
                    (card, searchFailed) = await SearchUnresolvedAsync(resolver, entry.Name, cancellationToken);
                    if (searchFailed)
                    {
                        warnings.Add("Card search was unavailable, so some names could not be checked.");
                    }
                }
            }

            if (card is null || !Guid.TryParse(card.Id, out var id) || id == Guid.Empty)
            {
                continue;
            }

            var name = DraftNameKey(card.Name);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (canonicalIds.TryAdd(name, id))
            {
                cards.TryAdd(id, new AgentCommandRunSpec.CardIdentity { Name = card.Name });
                resolvedCards.TryAdd(id, card);
            }

            ids.Add(sourceName, canonicalIds[name]);
        }

        foreach (var group in entries.Where(entry => ids.ContainsKey(DraftNameKey(entry.Name)))
            .GroupBy(entry => ids[DraftNameKey(entry.Name)]))
        {
            var categories = group.SelectMany(ReadCategories)
                .GroupBy(category => category, StringComparer.OrdinalIgnoreCase)
                .Select(names => names.First()).ToArray();
            if (categories.Length > 0)
            {
                cards[group.Key] = cards[group.Key] with { Categories = categories };
            }
        }

        return (ids, cards, resolvedCards);
    }

    private static async Task<(ScryfallCard? Card, bool Failed)> SearchUnresolvedAsync(
        IScryfallCardResolver resolver, string name, CancellationToken cancellationToken)
    {
        var frontFace = ScryfallCollectionIdentifier.ToFaceIdentifier(name);
        var retryFrontFace = !string.Equals(frontFace, name.Trim(), StringComparison.Ordinal)
            && !name.Contains(" / ", StringComparison.Ordinal) && !name.Contains(" // ", StringComparison.Ordinal);
        ScryfallCard? card;
        try
        {
            card = await resolver.SearchFallbackCardAsync(retryFrontFace ? frontFace : name, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (null, true);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var candidateName = retryFrontFace ? card?.Name.Replace(" // ", "//", StringComparison.Ordinal) : card?.Name;
        return (candidateName is not null && FoldName(candidateName) == FoldName(name) ? card : null, false);
    }

    // Keep both supplied faces in the draft key so a matching front face cannot hide a wrong back face.
    private static string DraftNameKey(string name)
    {
        var faces = name.Replace(" // ", " / ", StringComparison.Ordinal);
        var separator = faces.IndexOf(" / ", StringComparison.Ordinal);
        return separator < 0
            ? CardNormalizer.Normalize(name)
            : $"{CardNormalizer.Normalize(faces[..separator])} / {CardNormalizer.Normalize(faces[(separator + 3)..])}";
    }

    private static string FoldName(string name) => DraftNameKey(AccentFold.Fold(name));

    private static IEnumerable<string> ReadCategories(DeckEntry entry)
    {
        var hasLabels = entry.CategoryLabels is { Count: > 0 };
        var labels = hasLabels ? entry.CategoryLabels! : entry.Category?.Split(',') ?? [];
        // Moxfield supplies the board name as a fallback category for untagged entries.
        if (labels.Count == 1
            && (string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            && string.Equals(labels[0], entry.Board, StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        foreach (var label in labels)
        {
            var category = hasLabels ? label : label.Trim();
            if (!string.IsNullOrWhiteSpace(category) && category.Length <= 100 && !label.Any(char.IsControl))
            {
                yield return category;
            }
        }
    }

    private static string? PrintingKey(DeckEntry entry) =>
        ScryfallCardNameIndex.PrintingKey(entry.SetCode, entry.CollectorNumber);

    private static IReadOnlyList<(string Zone, AgentCandidateBoardKind Kind)> BoardKinds(Uri? uri)
    {
        if (uri is not null && DeckSourceHost.IsArchidekt(uri))
        {
            return [("maybeboard", AgentCandidateBoardKind.Maybeboard)];
        }

        if (uri is not null && DeckSourceHost.IsMoxfield(uri))
        {
            return [("sideboard", AgentCandidateBoardKind.Sideboard), ("maybeboard", AgentCandidateBoardKind.Considering)];
        }

        return [("sideboard", AgentCandidateBoardKind.Sideboard), ("maybeboard", AgentCandidateBoardKind.Maybeboard)];
    }

    private static IReadOnlyList<AgentCandidateBoard> BuildBoards(IReadOnlyList<DeckEntry> entries,
        IReadOnlyList<(string Zone, AgentCandidateBoardKind Kind)> boardKinds, IReadOnlyDictionary<string, Guid> ids,
        IReadOnlyList<AgentCommanderSlot> commanders, List<string> warnings)
    {
        var commanderIds = commanders.Select(slot => slot.CardId).ToHashSet();
        var boards = new List<AgentCandidateBoard>();
        var remaining = AgentCostTable.MaxCandidateBoardCards;
        var dropped = 0;
        foreach (var (zone, kind) in boardKinds)
        {
            var seen = new HashSet<Guid>();
            var kept = new List<Guid>();
            foreach (var entry in entries.Where(entry => entry.Board == zone))
            {
                if (!ids.TryGetValue(DraftNameKey(entry.Name), out var id))
                {
                    continue;
                }

                if (commanderIds.Contains(id))
                {
                    warnings.Add($"Commander omitted from {kind}: {entry.Name}");
                    continue;
                }

                if (!seen.Add(id))
                {
                    warnings.Add($"Duplicate omitted from {kind}: {entry.Name}");
                    continue;
                }

                if (remaining == 0)
                {
                    dropped++;
                    continue;
                }

                kept.Add(id);
                remaining--;
            }

            if (kept.Count > 0)
            {
                boards.Add(new AgentCandidateBoard { Kind = kind, CardIds = kept });
            }
        }

        if (dropped > 0)
        {
            warnings.Add($"Dropped {dropped} candidate cards beyond the {AgentCostTable.MaxCandidateBoardCards}-card cap.");
        }

        return boards;
    }
}
