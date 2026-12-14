using System.Collections.Concurrent;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Loading;

/// <summary>
/// Reuses successful source loads within one run or DI scope. Never register as a singleton
/// in the web app, because a long-lived instance would serve stale decks.
/// </summary>
public sealed class MemoizingDeckEntryLoader : IDeckEntryLoader
{
    private readonly IDeckEntryLoader _inner;
    private readonly ConcurrentDictionary<(string Source, UnrecognizedPasteBehavior Behavior), DeckSourceLoadResult> _cache = new();

    /// <summary>Wraps the loader used to fetch uncached decks.</summary>
    public MemoizingDeckEntryLoader(IDeckEntryLoader inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    /// <inheritdoc />
    public async Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Why: tuple string equality is ordinal; completed results avoid caching failures or cancellation.
        var key = (deckSource, unrecognizedBehavior);
        if (!_cache.TryGetValue(key, out var result))
        {
            // Why: concurrent cold calls may both load; only successful snapshots enter the cache.
            var loaded = await _inner.LoadFromSourceAsync(deckSource, unrecognizedBehavior, cancellationToken);
            result = _cache.GetOrAdd(key, Copy(loaded));
        }

        return Copy(result);
    }

    /// <inheritdoc />
    public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
        _inner.LoadAsync(request, cancellationToken);

    /// <inheritdoc />
    public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
        _inner.ValidateCommanderDeckSize(systemName, entries, requiredDeckSize);

    // Why: the result contains a mutable list, but individual DeckEntry records are immutable.
    private static DeckSourceLoadResult Copy(DeckSourceLoadResult result) => result with { Entries = new List<DeckEntry>(result.Entries) };
}
