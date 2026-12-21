using DeckFlow.Core.Content;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;

namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>
/// Resolves per-card categories from harvested knowledge, cached Oracle tags, or Scryfall Tagger.
/// </summary>
public sealed class CreatorDeckCategoryResolver
{
    // Why: Oracle tags change slowly, and a stale tag only shifts category buckets.
    private const int CardTagFreshnessDays = 30;
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyCachedTags =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    // Keep batches below SQLite's traditional limit of 999 SQL parameters.
    private const int BoardLookupBatchSize = 500;

    private readonly CategoryKnowledgeRepository _categoryKnowledgeRepository;
    private readonly IScryfallTaggerLookupService _taggerLookupService;
    private readonly ILogger<CreatorDeckCategoryResolver> _logger;
    private readonly ICreatorCardTagCache? _cardTagCache;

    /// <summary>
    /// Creates a category resolver that reuses fresh Tagger results when harvested categories or deck labels and board roles cannot resolve a card.
    /// </summary>
    public CreatorDeckCategoryResolver(
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        IScryfallTaggerLookupService taggerLookupService,
        ILogger<CreatorDeckCategoryResolver>? logger = null,
        IOptions<CreatorStyleOptions>? options = null,
        ICreatorCardTagCache? cardTagCache = null)
    {
        ArgumentNullException.ThrowIfNull(categoryKnowledgeRepository);
        ArgumentNullException.ThrowIfNull(taggerLookupService);
        _categoryKnowledgeRepository = categoryKnowledgeRepository;
        _taggerLookupService = taggerLookupService;
        _logger = logger ?? NullLogger<CreatorDeckCategoryResolver>.Instance;
        _cardTagCache = cardTagCache;
        UsesDeckCategoryLabels = options?.Value.UseDeckCategoryLabels ?? false;
    }

    /// <summary>
    /// Resolves categories for the supplied creator deck samples using the configured lookup mode.
    /// </summary>
    /// <param name="samples">Creator deck samples to inspect.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Category lookup for the counters, with per-entry overrides in deck-label mode.</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> ResolveAsync(
        IReadOnlyList<CreatorDeckSample> samples,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (UsesDeckCategoryLabels)
        {
            return await ResolveDeckLabelsAsync(samples, cancellationToken).ConfigureAwait(false);
        }

        var distinctNames = samples
            .SelectMany(sample => sample.Entries)
            .Select(entry => entry.Name?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var resolved = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var missingNames = new List<string>();
        foreach (var cardName in distinctNames)
        {
            var categories = await _categoryKnowledgeRepository
                .GetCategoriesAsync(cardName, cancellationToken)
                .ConfigureAwait(false);

            if (categories.Count == 0)
            {
                missingNames.Add(cardName);
                continue;
            }

            resolved[cardName] = NormalizeCategories(categories);
        }

        var cached = await ReadCachedTagsAsync(missingNames, cancellationToken).ConfigureAwait(false);
        foreach (var cardName in missingNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (cached.TryGetValue(cardName, out var cachedTags))
            {
                resolved[cardName] = NormalizeCategories(cachedTags);
                continue;
            }

            var tags = await LookupTagsAsync(cardName, cancellationToken).ConfigureAwait(false);
            if (tags is null)
            {
                continue;
            }

            resolved[cardName] = NormalizeCategories(tags);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return resolved;
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> ReadCachedTagsAsync(
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken)
    {
        if (_cardTagCache is null || cardNames.Count == 0)
        {
            return EmptyCachedTags;
        }

        try
        {
            return await _cardTagCache.GetAsync(
                cardNames, DateTimeOffset.UtcNow.AddDays(-CardTagFreshnessDays), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Failed to read cached Scryfall tags for {CardCount} cards", cardNames.Count);
            return EmptyCachedTags;
        }
    }

    private async Task SaveCachedTagsAsync(string cardName, IReadOnlyList<string> tags)
    {
        if (_cardTagCache is null)
        {
            return;
        }

        try
        {
            // Why: a completed lookup should survive cancellation during or just after its return.
            await _cardTagCache.SaveAsync(cardName, tags, DateTimeOffset.UtcNow, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to cache Scryfall tags for card {CardName}", cardName);
        }
    }

    private static string[] NormalizeCategories(IReadOnlyList<string> categories)
        => categories.Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal bool UsesDeckCategoryLabels { get; }

    private async Task<CategoryCounter.EntryCategoryMap> ResolveDeckLabelsAsync(
        IReadOnlyList<CreatorDeckSample> samples,
        CancellationToken cancellationToken)
    {
        var entryCategories = new Dictionary<DeckEntry, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);
        var untagged = new List<DeckEntry>();
        foreach (var entry in samples.SelectMany(sample => sample.Entries))
        {
            var labels = CategoryCounter.NormalizeEligibleCategories(
                entry.CategoryLabels ?? CategoryKnowledgeReporter.SplitCategories(entry.Category));
            if (labels.Count > 0)
            {
                entryCategories[entry] = labels;
            }
            else if (!string.IsNullOrWhiteSpace(entry.Name))
            {
                untagged.Add(entry);
            }
        }

        var fallbackNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var boardEntries in untagged.GroupBy(entry => entry.Board, StringComparer.OrdinalIgnoreCase))
        {
            var names = boardEntries.Select(entry => entry.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var inferredCategories = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var batch in names.Chunk(BoardLookupBatchSize))
            {
                var roles = await _categoryKnowledgeRepository
                    .GetBoardRolesForNamesAsync(batch, boardEntries.Key, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                foreach (var (name, categories) in roles)
                {
                    inferredCategories[name] = categories.Select(role => role.CanonicalRole).ToArray();
                }
            }

            foreach (var entry in boardEntries)
            {
                var name = entry.Name.Trim();
                if (inferredCategories.TryGetValue(name, out var categories) && categories.Count > 0)
                {
                    entryCategories[entry] = categories;
                }
                else
                {
                    fallbackNames.Add(name);
                }
            }
        }

        var resolved = new CategoryCounter.EntryCategoryMap(entryCategories);
        // Why: Cached Tagger results are shared across boards, so only read them after board-specific inference.
        var cached = await ReadCachedTagsAsync(fallbackNames, cancellationToken).ConfigureAwait(false);
        foreach (var name in fallbackNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (cached.TryGetValue(name, out var cachedTags))
            {
                resolved[name] = CategoryCounter.NormalizeEligibleCategories(cachedTags);
                continue;
            }

            var tags = await LookupTagsAsync(name, cancellationToken).ConfigureAwait(false);
            if (tags is not null)
            {
                resolved[name] = CategoryCounter.NormalizeEligibleCategories(tags);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return resolved;
    }

    private async Task<IReadOnlyList<string>?> LookupTagsAsync(string cardName, CancellationToken cancellationToken)
    {
        try
        {
            var tags = await _taggerLookupService.LookupOracleTagsAsync(cardName, cancellationToken).ConfigureAwait(false);

            // Why: Tagger returns an empty list both when a card has no tags and when a lookup fails.
            if (tags.Count > 0)
            {
                await SaveCachedTagsAsync(cardName, tags).ConfigureAwait(false);
            }

            return tags;
        }
        catch (BrokenCircuitException exception)
        {
            _logger.LogWarning(
                exception,
                "Scryfall tagger circuit is open for card {CardName}; skipping card",
                cardName);
            return null;
        }
    }
}
