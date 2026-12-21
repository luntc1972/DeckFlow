using DeckFlow.Core.Content;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Options;

namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>
/// Resolves per-card categories from harvested knowledge, deck labels, or the local Oracle tag index.
/// </summary>
public sealed class CreatorDeckCategoryResolver
{
    // Keep batches below SQLite's traditional limit of 999 SQL parameters.
    private const int BoardLookupBatchSize = 500;

    private readonly CategoryKnowledgeRepository _categoryKnowledgeRepository;
    private readonly IScryfallTaggerLookupService _taggerLookupService;

    /// <summary>
    /// Creates a category resolver that looks up Oracle tags when harvested categories or deck labels and board roles cannot resolve a card.
    /// </summary>
    public CreatorDeckCategoryResolver(
        CategoryKnowledgeRepository categoryKnowledgeRepository,
        IScryfallTaggerLookupService taggerLookupService,
        IOptions<CreatorStyleOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(categoryKnowledgeRepository);
        ArgumentNullException.ThrowIfNull(taggerLookupService);
        _categoryKnowledgeRepository = categoryKnowledgeRepository;
        _taggerLookupService = taggerLookupService;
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

        foreach (var cardName in missingNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tags = await _taggerLookupService.LookupOracleTagsAsync(cardName, cancellationToken).ConfigureAwait(false);
            resolved[cardName] = NormalizeCategories(tags);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return resolved;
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
        foreach (var name in fallbackNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tags = await _taggerLookupService.LookupOracleTagsAsync(name, cancellationToken).ConfigureAwait(false);
            resolved[name] = CategoryCounter.NormalizeEligibleCategories(tags);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return resolved;
    }
}
