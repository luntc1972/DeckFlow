using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using RestSharp;

namespace DeckFlow.Web.Services.Modular;

/// <summary>Resolves available Commander legality facts through the shared Scryfall collection pathway.</summary>
internal sealed class ModularCardLegalityResolver(
    IScryfallCardResolver scryfallCardResolver,
    ILogger<ModularCardLegalityResolver> logger,
    ModularLegalityFactsCache? cache = null,
    TimeProvider? timeProvider = null,
    TimeSpan? lookupBudget = null,
    int? maxUpstreamNames = null) : IModularCardLegalityResolver
{
    /// <summary>Maximum elapsed time for upstream lookup.</summary>
    internal static readonly TimeSpan DefaultLookupBudget = TimeSpan.FromSeconds(15);

    /// <summary>Maximum distinct uncached names sent upstream per resolve; names past the cap stay unverifiable.</summary>
    // Why: One realistic 100-card configuration plus headroom bounds upstream cost for requests with up to 600 names.
    // Cached names are unaffected because they cost no upstream call.
    internal const int DefaultMaxUpstreamNames = 150;

    /// <summary>Duration of upstream suppression following an outage.</summary>
    internal static readonly TimeSpan OutageBackoff = TimeSpan.FromMinutes(2);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private long _outageUntilUtcTicks;
    private readonly TimeSpan _lookupBudget = lookupBudget ?? DefaultLookupBudget;
    private readonly int _maxUpstreamNames = maxUpstreamNames ?? DefaultMaxUpstreamNames;
    private readonly ModularLegalityFactsCache _cache = cache ?? new ModularLegalityFactsCache(timeProvider ?? TimeProvider.System);

    /// <inheritdoc />
    public async Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in cardNames)
        {
            var key = CardNormalizer.Normalize(name);
            if (!string.IsNullOrWhiteSpace(key))
            {
                names.TryAdd(key, name);
            }
        }

        var facts = new Dictionary<string, ModularCardLegalityFacts>(StringComparer.OrdinalIgnoreCase);
        var misses = new List<(string Key, string Name, string Face)>();
        foreach (var pair in names)
        {
            if (_cache.TryGet(pair.Key, out var cached))
            {
                if (cached is not null)
                {
                    facts.Add(pair.Key, cached);
                }
            }
            else
            {
                var face = ScryfallCollectionIdentifier.ToFaceIdentifier(pair.Value);
                if (!string.IsNullOrWhiteSpace(face))
                {
                    misses.Add((pair.Key, pair.Value, face));
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (misses.Count == 0)
        {
            return new Snapshot(facts);
        }

        if (_timeProvider.GetUtcNow().UtcTicks < Volatile.Read(ref _outageUntilUtcTicks))
        {
            logger.LogInformation("Legality lookup suppressed for {MissCount} names", misses.Count);
            return new Snapshot(facts);
        }

        if (misses.Count > _maxUpstreamNames)
        {
            logger.LogInformation("Legality lookup capped at {MaxCount} of {MissCount} misses", _maxUpstreamNames, misses.Count);
        }

        using var budget = new CancellationTokenSource(_lookupBudget, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        foreach (var chunk in ScryfallBatching.Chunk(misses.Take(_maxUpstreamNames).ToArray(), ScryfallLimits.CollectionBatchSize))
        {
            var requestAdmitted = false;
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                var request = new RestRequest("cards/collection", Method.Post);
                request.AddJsonBody(new { identifiers = chunk.Select(pair => new { name = pair.Face }).ToArray() });
                var response = await scryfallCardResolver.ExecuteCollectionAsync(request, linked.Token, () => requestAdmitted = true);
                linked.Token.ThrowIfCancellationRequested();
                var statusCode = (int)response.StatusCode;
                if (statusCode is < 200 or >= 300 || response.Data is null)
                {
                    logger.LogWarning("Legality collection failed for {ChunkCount} of {NameCount} names (status {StatusCode})",
                        chunk.Count, names.Count, statusCode);
                    // Why: only upstream-health failures justify suppressing unrelated lookups.
                    if (IsUpstreamHealthFailure(statusCode))
                    {
                        MarkOutage();
                    }
                    break;
                }

                var chunkFacts = MatchFacts(chunk, response.Data.Data);
                foreach (var pair in chunkFacts)
                {
                    facts.Add(pair.Key, pair.Value);
                    _cache.SetPositive(pair.Key, pair.Value);
                }

                var notFound = (response.Data.NotFound ?? [])
                    .Where(identifier => identifier.Name is not null)
                    .Select(identifier => identifier.Name!)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var pair in chunk)
                {
                    if (!chunkFacts.ContainsKey(pair.Key) && notFound.Contains(pair.Face))
                    {
                        _cache.SetNegative(pair.Key);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested)
            {
                // Why: Expiry while queued at the shared ScryfallThrottle gate is not evidence of an outage.
                // After admission, expiry may indicate upstream slowness or rate limiting, so honor back-pressure.
                if (requestAdmitted)
                {
                    MarkOutage();
                }

                logger.LogWarning("Legality lookup budget expired with {ChunkCount} names in the current chunk", chunk.Count);
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Legality collection failed for {ChunkCount} of {NameCount} names ({ExceptionType})",
                    chunk.Count, names.Count, ex.GetType().Name);
                MarkOutage();
                break;
            }
        }

        return new Snapshot(facts);
    }

    // Why: a 2xx status reaches this check only when the response Data is null.
    private static bool IsUpstreamHealthFailure(int statusCode)
        => statusCode is 0 or 408 or 429 or >= 500 or (>= 200 and < 300);

    private void MarkOutage()
        => Interlocked.Exchange(ref _outageUntilUtcTicks, (_timeProvider.GetUtcNow() + OutageBackoff).UtcTicks);

    private static Dictionary<string, ModularCardLegalityFacts> MatchFacts(
        IReadOnlyList<(string Key, string Name, string Face)> chunk, IReadOnlyList<ScryfallCard> cards)
    {
        var matches = new Dictionary<string, ScryfallCard>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in cards)
        {
            AddMatch(card.Name, card);
            foreach (var face in card.CardFaces ?? [])
            {
                AddMatch(face.Name, card);
            }
        }

        var facts = new Dictionary<string, ModularCardLegalityFacts>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in chunk)
        {
            var key = MatchKey(pair.Name);
            if (key is null || !matches.TryGetValue(key, out var card))
            {
                continue;
            }

            var oracleTexts = new[] { card.OracleText }.Concat((card.CardFaces ?? []).Select(face => face.OracleText)).ToArray();
            var resolved = ModularCardLegalityRules.CreateFacts(card.Name, card.TypeLine, oracleTexts, card.ColorIdentity, card.Legalities);
            if (resolved is not null)
            {
                facts.Add(pair.Key, resolved);
            }
        }

        return facts;

        void AddMatch(string name, ScryfallCard card)
        {
            var key = MatchKey(name);
            if (key is not null)
            {
                matches.TryAdd(key, card);
            }
        }
    }

    private static string? MatchKey(string name) => CommanderSearchKey.Normalize(CardNormalizer.Normalize(name));

    private sealed class Snapshot(Dictionary<string, ModularCardLegalityFacts> facts) : IModularCardLegalityCatalog
    {
        private readonly Dictionary<string, ModularCardLegalityFacts> _facts = facts;

        public ModularCardLegalityFacts? GetFacts(string normalizedCardName)
            => _facts.TryGetValue(normalizedCardName, out var value) ? value : null;
    }
}
