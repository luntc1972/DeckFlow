using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services.CreatorStyle;

namespace DeckFlow.Studio.ViewModels;

internal sealed class CreatorDeckCuration(
    IReadOnlyList<CreatorDeckCacheEntry> cached,
    IReadOnlyDictionary<(string? Platform, string DeckId), CreatorDeckSelection> selections,
    IReadOnlyDictionary<(string? Platform, string DeckId), CreatorSkippedDeck> skipped)
{
    internal int CachedCount => cached.Count;

    internal int IncludedCount => cached.Count(deck => IsCounted((deck.Platform, deck.DeckId)));

    internal static async Task<CreatorDeckCuration> LoadAsync(
        ICreatorDeckCacheStore cacheStore,
        ICreatorDeckCurationStore curationStore,
        string slug,
        CancellationToken cancellationToken = default)
    {
        var cached = await cacheStore.GetByCreatorAsync(slug, cancellationToken);
        var selections = await curationStore.GetSelectionsAsync(slug, cancellationToken);
        var skipped = await curationStore.GetSkippedAsync(slug, cancellationToken);

        return new CreatorDeckCuration(
            cached,
            selections.ToDictionary(deck => (deck.Platform, deck.DeckId)),
            skipped.ToDictionary(deck => ((string?)deck.Platform, deck.DeckId)));
    }

    internal async Task<IReadOnlyList<CreatorDeckCurationRow>> LoadRowsAsync(
        ICreatorDeckCurationStore curationStore, string slug, CancellationToken cancellationToken = default)
    {
        var manualDecks = await curationStore.GetManualDecksAsync(slug, cancellationToken);
        var deckMetrics = await curationStore.GetDeckMetricsAsync(slug, cancellationToken);
        HashSet<(string? Platform, string DeckId)> manual = manualDecks
            .Select(deck => ((string?)deck.Platform, deck.DeckId)).ToHashSet();
        Dictionary<(string? Platform, string DeckId, string Metric), double> metrics = deckMetrics
            .ToDictionary(metric => ((string?)metric.Platform, metric.DeckId, metric.Metric), metric => metric.Value);
        Dictionary<(string? Platform, string DeckId), CreatorDeckCacheEntry> cacheByDeck = cached
            .ToDictionary(deck => (deck.Platform, deck.DeckId));

        var rows = new List<CreatorDeckCurationRow>();
        foreach ((string? Platform, string DeckId) key in cacheByDeck.Keys.Union(skipped.Keys)
            .OrderBy(key => key.Platform, StringComparer.Ordinal).ThenBy(key => key.DeckId, StringComparer.Ordinal))
        {
            CreatorDeckCacheEntry? deck = cacheByDeck.GetValueOrDefault(key);
            CreatorSkippedDeck? skip = skipped.GetValueOrDefault(key);
            CreatorDeckSelection? selection = selections.GetValueOrDefault(key);
            bool counted = CreatorDeckSelection.IsDeckCounted(skip is not null, selection);
            // Why: Legacy cache sizes can include optional boards that the undersized check does not count.
            int cardCount = skip?.CardCount ?? (selection?.AutoExclusionReason == StapleStripper.UndersizedMarker
                ? CreatorMainDeck.GetEntries(deck!.Entries).Sum(entry => entry.Quantity)
                : deck!.Size);
            rows.Add(new CreatorDeckCurationRow
            {
                DeckId = key.DeckId,
                DeckName = skip?.DeckName ?? deck?.DeckName,
                Platform = key.Platform,
                IsManual = manual.Contains(key),
                CardCount = cardCount,
                IsCounted = counted,
                IncludedOverride = selection?.IncludedOverride,
                HasAutomaticExclusion = selection?.AutoExclusionReason is not null,
                IsSkipped = skip is not null,
                Reason = GetReason(skip, selection, cardCount),
                Health = counted && metrics.TryGetValue((key.Platform, key.DeckId, CreatorDeckMetricKeys.HealthScore), out double health)
                    ? health : null,
                Combos = counted && metrics.TryGetValue((key.Platform, key.DeckId, CreatorDeckMetricKeys.IncludedCombosPerDeck), out double combos)
                    ? combos : null
            });
        }

        return rows;
    }

    private bool IsCounted((string? Platform, string DeckId) key)
        => CreatorDeckSelection.IsDeckCounted(skipped.ContainsKey(key), selections.GetValueOrDefault(key));

    private static string? GetReason(CreatorSkippedDeck? skip, CreatorDeckSelection? selection, int cardCount)
    {
        // Why: An oversized observation takes precedence even when the owner has a saved override.
        if (skip is not null)
        {
            return $"Oversized ({skip.CardCount} cards) — never measured";
        }

        return selection switch
        {
            { IncludedOverride: false } => "Excluded by owner",
            { AutoExclusionReason: StapleStripper.UndersizedMarker } => $"Undersized ({cardCount} cards) — excluded by default",
            { AutoExclusionReason: StapleStripper.NearPreconMarker } => "Near-duplicate of another of this builder's decks (excluded by default)",
            _ => null
        };
    }
}
