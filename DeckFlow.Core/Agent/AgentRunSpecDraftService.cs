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

    private readonly IDeckEntryLoader _deckEntryLoader;
    private readonly IScryfallRestClientFactory _scryfallRestClientFactory;
    private readonly ResiliencePipelineProvider<string> _pipelineProvider;

    /// <summary>Initializes the service with its deck, Scryfall and resilience dependencies.</summary>
    public AgentRunSpecDraftService(
        IDeckEntryLoader deckEntryLoader,
        IScryfallRestClientFactory scryfallRestClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider)
    {
        ArgumentNullException.ThrowIfNull(deckEntryLoader);
        ArgumentNullException.ThrowIfNull(scryfallRestClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        _deckEntryLoader = deckEntryLoader;
        _scryfallRestClientFactory = scryfallRestClientFactory;
        _pipelineProvider = pipelineProvider;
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

        var (ids, canonicalCards) = await ResolveAsync(entries, cancellationToken);
        var unresolvedDeck = new List<string>();
        foreach (var group in entries.GroupBy(entry => CardNormalizer.Normalize(entry.Name)))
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
            return new AgentRunSpecDraftResult(null, warnings, $"Unresolved initial deck cards: {string.Join(", ", unresolvedDeck)}");
        }

        var initialDeck = entries.Where(entry => entry.Board is Commander or Mainboard)
            .GroupBy(entry => (Id: ids[CardNormalizer.Normalize(entry.Name)],
                Zone: entry.Board == Commander ? AgentZone.CommandZone : AgentZone.MainDeck))
            .Select(group => new AgentCardQuantity
            {
                CardId = group.Key.Id,
                Zone = group.Key.Zone,
                Quantity = group.Sum(entry => entry.Quantity)
            }).ToArray();
        var commanders = initialDeck.Where(entry => entry.Zone == AgentZone.CommandZone)
            .Select((entry, index) => new AgentCommanderSlot { CardId = entry.CardId, Slot = index + 1 }).ToArray();
        if (commanders.Length is < 1 or > 2 || initialDeck.Any(entry => entry.Quantity <= 0))
        {
            return new AgentRunSpecDraftResult(null, warnings,
                "The initial deck needs one or two distinct commanders and positive card quantities.");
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
        return new AgentRunSpecDraftResult(spec, warnings, null);
    }

    private async Task<(Dictionary<string, Guid> Ids, Dictionary<Guid, AgentCommandRunSpec.CardIdentity> Cards)> ResolveAsync(
        IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        var distinct = entries.GroupBy(entry => CardNormalizer.Normalize(entry.Name))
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
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var canonicalIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var cards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>();
        foreach (var entry in distinct)
        {
            var sourceName = CardNormalizer.Normalize(entry.Name);
            var card = (PrintingKey(entry) is { } printing ? cardsByPrinting[printing].FirstOrDefault() : null)
                ?? cardsByName[sourceName].FirstOrDefault();
            if (card is null || !Guid.TryParse(card.Id, out var id) || id == Guid.Empty)
            {
                continue;
            }

            var name = CardNormalizer.Normalize(card.Name);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (canonicalIds.TryAdd(name, id))
            {
                cards.Add(id, new AgentCommandRunSpec.CardIdentity { Name = card.Name });
            }

            ids.Add(sourceName, canonicalIds[name]);
        }

        foreach (var group in entries.Where(entry => ids.ContainsKey(CardNormalizer.Normalize(entry.Name)))
            .GroupBy(entry => ids[CardNormalizer.Normalize(entry.Name)]))
        {
            var categories = group.SelectMany(ReadCategories)
                .GroupBy(category => category, StringComparer.OrdinalIgnoreCase)
                .Select(names => names.First()).ToArray();
            if (categories.Length > 0)
            {
                cards[group.Key] = cards[group.Key] with { Categories = categories };
            }
        }

        return (ids, cards);
    }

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
                if (!ids.TryGetValue(CardNormalizer.Normalize(entry.Name), out var id))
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
