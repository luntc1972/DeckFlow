using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

    private readonly CategoryKnowledgeRepository _categoryKnowledgeRepository;
    private readonly IScryfallTaggerLookupService _taggerLookupService;
    private readonly ILogger<CreatorDeckCategoryResolver> _logger;
    private readonly ICreatorCardTagCache? _cardTagCache;

    /// <summary>
    /// Creates a category resolver that prefers harvested categories and reuses fresh Tagger results for repository misses.
    /// </summary>
    public CreatorDeckCategoryResolver(
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        IScryfallTaggerLookupService taggerLookupService,
        ILogger<CreatorDeckCategoryResolver>? logger = null,
        ICreatorCardTagCache? cardTagCache = null)
    {
        ArgumentNullException.ThrowIfNull(categoryKnowledgeRepository);
        ArgumentNullException.ThrowIfNull(taggerLookupService);
        _categoryKnowledgeRepository = categoryKnowledgeRepository;
        _taggerLookupService = taggerLookupService;
        _logger = logger ?? NullLogger<CreatorDeckCategoryResolver>.Instance;
        _cardTagCache = cardTagCache;
    }

    /// <summary>
    /// Resolves categories for each distinct card name present in the supplied creator deck samples.
    /// </summary>
    /// <param name="samples">Creator deck samples to inspect.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Case-insensitive card-name map to multi-bucket category labels.</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> ResolveAsync(
        IReadOnlyList<CreatorDeckSample> samples,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(samples);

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

            IReadOnlyList<string> tags;
            try
            {
                tags = await _taggerLookupService.LookupOracleTagsAsync(cardName, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (BrokenCircuitException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Scryfall tagger circuit is open for card {CardName}; skipping card",
                    cardName);
                continue;
            }

            // Why: Tagger returns an empty list both when a card has no tags and when a lookup fails.
            if (tags.Count > 0)
            {
                await SaveCachedTagsAsync(cardName, tags).ConfigureAwait(false);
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
}
