using System.Net;
using System.Text.RegularExpressions;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Normalization;
using RestSharp;
using CoreScryfallCollectionIdentifier = DeckFlow.Core.Normalization.ScryfallCollectionIdentifier;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Raised when the shared <c>cards/collection</c> batch call itself returns a non-success status or a
/// null payload. This is intentionally a DISTINCT type from a plain <see cref="HttpRequestException"/>
/// thrown by a caller's per-name fallback delegate: consuming services re-label ONLY the
/// collection-call failure with their own deck/tool-specific message, and let a fallback-search
/// failure propagate with its ORIGINAL message so it keeps routing through
/// <c>UpstreamErrorMessageBuilder</c> exactly as it did pre-Phase-83 (WR-01). Because it derives from
/// <see cref="HttpRequestException"/>, existing broad <c>catch (HttpRequestException)</c> handlers
/// (e.g. the controllers) still catch it unchanged.
/// </summary>
internal sealed class ScryfallReferenceCollectionException : HttpRequestException
{
    /// <summary>Creates the exception, preserving the upstream status code.</summary>
    public ScryfallReferenceCollectionException(string message, HttpStatusCode? statusCode)
        : base(message, inner: null, statusCode)
    {
    }
}

/// <summary>
/// One resolved Scryfall reference: the caller's ORIGINAL request name (never the normalized
/// submission, never the returned card's own name), the resolved card, and whether the resolution
/// came from the per-caller fallback strategy rather than a direct collection hit.
/// </summary>
internal sealed record ScryfallReferenceResolution(
    string RequestName,
    ScryfallCard Card,
    ScryfallCollectionProtocolBand Band)
{
    public bool FromFallback => Band == ScryfallCollectionProtocolBand.Fallback;
}

/// <summary>
/// Result of a batch resolution: each resolved reference in original request order, plus an oracle
/// name map keyed by the original request name -> the returned card's own <c>Name</c>.
/// </summary>
internal sealed record ScryfallBatchResolution(
    IReadOnlyList<ScryfallReferenceResolution> Resolutions,
    IReadOnlyDictionary<string, string> OracleNameMap);

/// <summary>
/// Shared Scryfall reference-RESOLUTION collaborator (Cluster A / PKTSVC-02 from Phase 83
/// research). Wraps the already-registered <see cref="IScryfallCardResolver"/> with the
/// batch-chunk(75) -&gt; cards/collection -&gt; validate -&gt; match-back -&gt; per-miss-fallback loop
/// mechanically shared by <c>DeckAnalysisPacketService.LookupCardReferencesAsync</c>,
/// <c>DeckComparisonService.LookupCardDetailsAsync</c>, and
/// <c>MetaGapService.ResolveOracleNameMapAsync</c>. It does NOT construct an <c>HttpClient</c> or a
/// Polly pipeline directly -- every upstream call is routed through the injected
/// <see cref="IScryfallCardResolver"/> (which already owns RestSharp/Polly/<c>ScryfallThrottle</c>).
/// </summary>
/// <remarks>
/// LOAD-BEARING behaviors preserved from the three current implementations (do not "fix"):
/// <list type="number">
/// <item>Results are keyed by the caller's ORIGINAL request name, not the normalized submission and
/// not the returned card's <c>Name</c>.</item>
/// <item>Collection hits are matched back by comparing the ORIGINAL request name to the RETURNED
/// card's <c>Name</c> (Ordinal-IgnoreCase). When <c>normalizeForScryfall</c>-equivalent
/// normalization is ON, it affects ONLY the submitted identifier -- never the match key -- so a
/// single-slash Archidekt name (<c>"A / B"</c>) that normalizes to <c>"A // B"</c> on submission and
/// gets returned as <c>"A // B"</c> will NOT match its original <c>"A / B"</c> request and falls
/// through to the fallback strategy, exactly as today.</item>
/// <item>The fallback strategy is a required delegate parameter -- Analysis's
/// <c>SearchPrintingFallbackCardAsync</c> and Comparison/MetaGap's <c>SearchFallbackCardAsync</c>
/// are intentionally different and neither is hardcoded here.</item>
/// <item>The non-2xx / null-<c>Data</c> collection response throws the same
/// <see cref="HttpRequestException"/> shape (upstream status preserved) as today -- relaxed for
/// no caller.</item>
/// <item>After the raw match-back above, any request names it left unmatched get ONE additional,
/// punctuation-tolerant, slash-preserving pass over the SAME already-received response (zero extra
/// Scryfall calls), matching only keys that are unambiguous on both sides. This pass is additive:
/// it never overrides a raw-pass result and never suppresses the fallback for a name it does not
/// confidently match. See <c>docs/decisions/0004-scryfall-batch-match-key-asymmetry.md</c>.</item>
/// </list>
/// This collaborator ends at "resolved references (original name + card + fallback flag) + oracle
/// name map" -- mechanic-name extraction, <c>CardReference</c> construction, the Analysis
/// <c>displayName</c> logic, and stat-input mapping stay in each consuming service.
/// </remarks>
public sealed partial class ScryfallReferenceResolver
{
    private readonly IScryfallCollectionProtocol _collectionProtocol;
    private readonly IScryfallCollectionNameCache _collectionCardCache;

    /// <summary>Reads an already-cached card identity without making a network request.</summary>
    internal IReadOnlyList<string>? GetCachedColorIdentity(string cardName)
        => _collectionCardCache.TryGetName(CoreScryfallCollectionIdentifier.ToFaceIdentifier(cardName), out var card)
            ? card?.ColorIdentity
            : null;

    /// <summary>
    /// Creates a resolver over the shared collection cache.
    /// </summary>
    /// <remarks>
    /// The cache is REQUIRED, not optional. A cache-less resolver re-posts every identifier to
    /// <c>cards/collection</c>, and when the parameter defaulted, <c>new ScryfallReferenceResolver(resolver)</c>
    /// compiled and produced exactly that silently.
    /// </remarks>
    public ScryfallReferenceResolver(
        IScryfallCardResolver scryfallCardResolver,
        IScryfallCollectionNameCache collectionCardCache)
        : this(new ScryfallCollectionProtocol(scryfallCardResolver), collectionCardCache)
    {
    }

    /// <summary>
    /// Creates a resolver over an explicit collection protocol and the shared collection cache.
    /// </summary>
    public ScryfallReferenceResolver(
        IScryfallCollectionProtocol collectionProtocol,
        IScryfallCollectionNameCache collectionCardCache)
    {
        ArgumentNullException.ThrowIfNull(collectionProtocol);
        ArgumentNullException.ThrowIfNull(collectionCardCache);
        _collectionProtocol = collectionProtocol;
        _collectionCardCache = collectionCardCache;
    }

    /// <summary>
    /// Plans the groups a caller should hand to <see cref="ResolveBatchAsync"/> one at a time when
    /// it needs per-call failure isolation and cannot simply pass the whole list.
    /// </summary>
    /// <remarks>
    /// Why this exists (UAT finding 2, 2026-08-19): a caller that chunks the list itself pins the
    /// POST count at ITS chunk count, so the partition-BEFORE-chunking fix inside
    /// <see cref="ResolveBatchAsync"/> can never collapse POSTs across those chunks -- every chunk
    /// keeps a cold member and every chunk still POSTs. This returns the same grouping
    /// <see cref="ResolveBatchAsync"/> would build internally for the whole list: each warm group
    /// keeps its ORIGINAL chunk boundaries, because pooling every warm name into one group could
    /// collide two cached cards that share an ADR-0004 match key but never shared a response; only
    /// the COLD remainder is pooled and re-chunked, which is where the saving is.
    ///
    /// Warmth is a SNAPSHOT: the shared cache is a DI singleton, so a concurrent request can warm
    /// part of a planned-cold group before it is resolved. That can only REMOVE POSTs -- the
    /// now-warm identifier drops out of the submitted set. It is NOT result-neutral, though: the
    /// newly warm name moves into the warm match scope while its group-mates stay in the cold one,
    /// which is the same warm/cold scope split ADR-0004 accepts as resolving MORE names, never
    /// fewer. No deterministic test pins that race; it is a documented, benign divergence.
    /// </remarks>
    /// <param name="requestNames">Card names to resolve, in caller order.</param>
    /// <returns>Groups to resolve in order; empty when <paramref name="requestNames"/> is empty.</returns>
    internal IReadOnlyList<IReadOnlyList<string>> PlanBatchResolveGroups(IReadOnlyList<string> requestNames)
    {
        ArgumentNullException.ThrowIfNull(requestNames);

        var groups = new List<IReadOnlyList<string>>();
        var coldNames = new List<string>();
        foreach (var chunk in ScryfallBatching.Chunk(requestNames, ScryfallLimits.CollectionBatchSize))
        {
            var warmNames = new List<string>();
            foreach (var requestName in chunk)
            {
                var identifier = CoreScryfallCollectionIdentifier.ToFaceIdentifier(requestName);
                if (_collectionCardCache.TryGetName(identifier, out _))
                {
                    warmNames.Add(requestName);
                }
                else
                {
                    coldNames.Add(requestName);
                }
            }

            if (warmNames.Count > 0)
            {
                groups.Add(warmNames);
            }
        }

        foreach (var chunk in ScryfallBatching.Chunk(coldNames, ScryfallLimits.CollectionBatchSize))
        {
            groups.Add(chunk);
        }

        return groups;
    }

    /// <summary>
    /// Resolves a batch of card names: chunks into batches of <c>75</c>, submits
    /// <c>cards/collection</c> with single-face identifiers from
    /// <see cref="CoreScryfallCollectionIdentifier.ToFaceIdentifier(string)"/>, validates 2xx + non-null
    /// <c>Data</c>, matches returned cards back to the ORIGINAL request name, and dispatches
    /// <paramref name="fallbackStrategy"/> for each still-unresolved original name.
    /// </summary>
    /// <param name="requestNames">Original request names, already de-duplicated/ordered by the caller.</param>
    /// <param name="fallbackStrategy">Per-caller miss-handling strategy (e.g. printed-name-fallback vs exact-name-fallback).</param>
    /// <param name="normalizeForScryfall">Retained for caller compatibility; collection identifiers always use single-face names. Never affects the match key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="batchFallbackStrategy">
    /// Optional opt-in batch-capable sibling of <paramref name="fallbackStrategy"/>: called once with
    /// every still-unresolved name in a chunk instead of once per name. <c>null</c> means today's
    /// behavior exactly -- the per-name loop runs unchanged. Only the exact-name strategy is batchable;
    /// callers on the printing strategy must pass <c>null</c>. Deliberately pinned as the LAST
    /// parameter (after <paramref name="cancellationToken"/>): the method already carries two optional
    /// parameters in this shape, and inserting a new one earlier would silently re-bind the positional
    /// arguments at existing call sites.
    /// </param>
    internal async Task<ScryfallBatchResolution> ResolveBatchAsync(
        IReadOnlyList<string> requestNames,
        Func<string, CancellationToken, Task<ScryfallCard?>> fallbackStrategy,
        bool normalizeForScryfall = false,
        CancellationToken cancellationToken = default,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ScryfallCard>?>>? batchFallbackStrategy = null)
    {
        ArgumentNullException.ThrowIfNull(requestNames);
        ArgumentNullException.ThrowIfNull(fallbackStrategy);

        if (requestNames.Count == 0)
        {
            return new ScryfallBatchResolution(
                Array.Empty<ScryfallReferenceResolution>(),
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }

        var resolved = new Dictionary<string, ScryfallReferenceResolution>(StringComparer.OrdinalIgnoreCase);
        var oracleNameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Why: partition BEFORE chunking the POSTs. Chunking the unfiltered list fixes the POST
        // count at the chunk count of every request name, so warmth spread across chunk boundaries
        // leaves each chunk holding a cold member and each chunk still POSTs. Filtering inside the
        // loop can never reduce the loop count -- the same F-1 defect already fixed at site 3.
        // Why the warm names keep their ORIGINAL chunk boundaries: the ADR-0004 tolerant pass
        // declines a key that is ambiguous on either side, so pooling every warm name into one
        // pseudo-chunk could collide two cached cards that shared a key but never shared a response,
        // costing a fallback search. Only the COLD remainder is re-chunked.
        var coldNames = new List<string>();
        foreach (var chunk in ScryfallBatching.Chunk(requestNames, ScryfallLimits.CollectionBatchSize))
        {
            var warmNames = new List<string>();
            var warmCards = new List<ScryfallCard>();
            var warmIdentifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var requestName in chunk)
            {
                var identifier = CoreScryfallCollectionIdentifier.ToFaceIdentifier(requestName);
                if (!_collectionCardCache.TryGetName(identifier, out var cachedCard))
                {
                    coldNames.Add(requestName);
                    continue;
                }

                warmNames.Add(requestName);
                if (cachedCard is not null && warmIdentifiers.Add(identifier))
                {
                    warmCards.Add(cachedCard);
                }
            }

            // Why: the cached set is its own pseudo-chunk -- no POST, but BOTH match passes. Giving
            // warm names only the raw pass would send a punctuation-drifted warm name to
            // fallbackStrategy, buying an EXTRA Scryfall search on the warm path.
            if (warmNames.Count > 0)
            {
                await MatchChunkAsync(warmNames, warmCards).ConfigureAwait(false);
            }
        }

        foreach (var chunk in ScryfallBatching.Chunk(coldNames, ScryfallLimits.CollectionBatchSize))
        {
            string[] chunkIdentifiers = chunk
                .Select(CoreScryfallCollectionIdentifier.ToFaceIdentifier)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var cachedCards = new List<ScryfallCard>();
            var identifiersToSubmit = new List<string>();
            foreach (var identifier in chunkIdentifiers)
            {
                if (_collectionCardCache.TryGetName(identifier, out var cachedCard))
                {
                    if (cachedCard is not null)
                    {
                        cachedCards.Add(cachedCard);
                    }

                    continue;
                }

                identifiersToSubmit.Add(identifier);
            }

            var cards = new List<ScryfallCard>(cachedCards);
            ScryfallCollectionProtocolResponse response = await _collectionProtocol.ResolveAsync(
                new ScryfallCollectionProtocolRequest(identifiersToSubmit),
                cancellationToken).ConfigureAwait(false);

            if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300 || !response.HasPayload)
            {
                throw new ScryfallReferenceCollectionException(
                    $"Scryfall card reference lookup (cards/collection) returned HTTP {(int)response.StatusCode}.",
                    response.StatusCode);
            }

            cards.AddRange(response.Cards);

            if (identifiersToSubmit.Count > 0)
            {
                var returnedCards = response.Cards
                    .Select((card, index) => (Card: card, Index: index))
                    .ToList();
                var cacheEntries = new List<(string Identifier, ScryfallCard? Card)>();
                var exactPairedIdentifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var exactPairedCardIndexes = new HashSet<int>();
                var unambiguousCardByIdentifier = returnedCards
                    .GroupBy(card => CoreScryfallCollectionIdentifier.ToFaceIdentifier(card.Card.Name), StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

                foreach (var identifier in identifiersToSubmit)
                {
                    if (unambiguousCardByIdentifier.TryGetValue(identifier, out var card))
                    {
                        cacheEntries.Add((identifier, card.Card));
                        exactPairedIdentifiers.Add(identifier);
                        exactPairedCardIndexes.Add(card.Index);
                    }
                }

                var unambiguousLeftoverCardByKey = returnedCards
                    .Where(card => !exactPairedCardIndexes.Contains(card.Index))
                    .GroupBy(card => BatchMatchKey(CoreScryfallCollectionIdentifier.ToFaceIdentifier(card.Card.Name)))
                    .Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.First());

                foreach (var identifierGroup in identifiersToSubmit
                             .Where(identifier => !exactPairedIdentifiers.Contains(identifier))
                             .GroupBy(BatchMatchKey))
                {
                    if (identifierGroup.Count() != 1
                        || !unambiguousLeftoverCardByKey.TryGetValue(identifierGroup.Key, out var card))
                    {
                        continue;
                    }

                    cacheEntries.Add((identifierGroup.First(), card.Card));
                }

                foreach (var identifier in identifiersToSubmit)
                {
                    if (response.NotFound.Any(notFound =>
                            string.Equals(notFound.Name, identifier, StringComparison.Ordinal)) == true)
                    {
                        cacheEntries.Add((identifier, null));
                    }
                }

                foreach (var (identifier, card) in cacheEntries)
                {
                    if (card is null)
                    {
                        _collectionCardCache.SetNameCollectionMiss(identifier);
                        continue;
                    }

                    _collectionCardCache.SetNamePositive(identifier, card);
                }
            }

            await MatchChunkAsync(chunk, cards).ConfigureAwait(false);
        }

        var orderedResolutions = requestNames
            .Where(resolved.ContainsKey)
            .Select(name => resolved[name])
            .ToList();

        return new ScryfallBatchResolution(orderedResolutions, oracleNameMap);

        // Why: shared by the cold chunks and the warm pseudo-chunk so the ADR-0004 tolerant pass can
        // never drift between the two paths. Match scope stays PER-RESPONSE: matching run-wide widens
        // the ambiguity pool, so a key unambiguous inside one response could decline run-wide and cost
        // an extra fallback search.
        async Task MatchChunkAsync(IReadOnlyList<string> chunk, List<ScryfallCard> cards)
        {
            // Why: one pass records the exact matches and collects the leftovers the tolerant pass
            // below needs, instead of scanning the response twice. TryGetValue recovers the caller's
            // original spelling, which is the only reason the exact match needs a lookup at all.
            var chunkNames = new HashSet<string>(chunk, StringComparer.OrdinalIgnoreCase);
            var unclaimedCards = new List<ScryfallCard>();
            foreach (var card in cards)
            {
                if (!chunkNames.TryGetValue(card.Name, out var matchingName))
                {
                    unclaimedCards.Add(card);
                    continue;
                }

                oracleNameMap[matchingName] = card.Name;
                var band = string.Equals(
                    CoreScryfallCollectionIdentifier.ToFaceIdentifier(matchingName),
                    matchingName,
                    StringComparison.OrdinalIgnoreCase)
                    ? ScryfallCollectionProtocolBand.Identifier
                    : ScryfallCollectionProtocolBand.ExactName;
                resolved[matchingName] = new ScryfallReferenceResolution(matchingName, card, band);
            }

            // Second pass (ADR 0004): punctuation-tolerant, slash-preserving match over the SAME
            // response, for names the raw pass above left unmatched. Zero additional Scryfall calls.
            // Why both sides are scoped to THIS chunk: filtering cards against the run-wide
            // oracleNameMap would hide a card from a later chunk merely because an earlier chunk had
            // already claimed that name, costing a needless fallback search for the drifted spelling.
            var unmatchedNames = chunk.Where(name => !resolved.ContainsKey(name)).ToList();
            if (unmatchedNames.Count > 0)
            {
                // Why: a key may match ONLY when it is unambiguous on BOTH sides. If two distinct
                // names collapse to one key, neither is matched rather than one matched arbitrarily.
                var unambiguousCardByKey = unclaimedCards
                    .GroupBy(card => BatchMatchKey(card.Name))
                    .Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.First());

                foreach (var nameGroup in unmatchedNames.GroupBy(BatchMatchKey))
                {
                    if (nameGroup.Count() != 1
                        || !unambiguousCardByKey.TryGetValue(nameGroup.Key, out var card))
                    {
                        continue;
                    }

                    var requestName = nameGroup.First();
                    oracleNameMap[requestName] = card.Name;
                    resolved[requestName] = new ScryfallReferenceResolution(
                        requestName,
                        card,
                        ScryfallCollectionProtocolBand.ExactName);
                }
            }

            var stillUnresolved = chunk.Where(name => !resolved.ContainsKey(name)).ToList();
            if (stillUnresolved.Count == 0)
            {
                // Why: a chunk with zero misses issues no fallback request at all, batched or per-name.
                return;
            }

            IReadOnlyList<string> residualNames = stillUnresolved;
            if (batchFallbackStrategy is not null)
            {
                IReadOnlyList<ScryfallCard>? batchResults =
                    await batchFallbackStrategy(stillUnresolved, cancellationToken).ConfigureAwait(false);

                if (batchResults is not null)
                {
                    // Why the same unambiguous-on-both-sides discipline as the collection match-back
                    // above (T-06-06): a key ambiguous on either side must match nothing rather than
                    // matching arbitrarily. Every card NOT claimed here -- because its key collided
                    // with another card's, or with another name's, or matched no name at all -- is
                    // "unattributed" and is exactly the signal that a residual per-name retry can
                    // recover something (see the divergent-name vector this guards, e.g. a printed
                    // name resolving to a differently-named canonical card).
                    var uniqueNameByKey = stillUnresolved
                        .GroupBy(BatchMatchKey)
                        .Where(group => group.Count() == 1)
                        .ToDictionary(group => group.Key, group => group.First());

                    var uniqueCardByKey = batchResults
                        .GroupBy(card => BatchMatchKey(card.Name))
                        .Where(group => group.Count() == 1)
                        .ToDictionary(group => group.Key, group => group.First());

                    var claimedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var claimedCardCount = 0;
                    foreach (var (key, card) in uniqueCardByKey)
                    {
                        if (!uniqueNameByKey.TryGetValue(key, out var requestName))
                        {
                            continue;
                        }

                        oracleNameMap[requestName] = card.Name;
                        resolved[requestName] = new ScryfallReferenceResolution(
                            requestName,
                            card,
                            ScryfallCollectionProtocolBand.Fallback);
                        claimedNames.Add(requestName);
                        claimedCardCount++;
                    }

                    var unattributedCount = batchResults.Count - claimedCardCount;
                    residualNames = stillUnresolved.Where(name => !claimedNames.Contains(name)).ToList();

                    if (unattributedCount == 0)
                    {
                        // Why: every remaining unmatched name is a genuine miss -- left unresolved
                        // exactly as today, with no extra request. Retrying it per-name would only
                        // re-confirm the miss at one throttled request each.
                        return;
                    }
                }

                // batchResults is null (the 400 sentinel): degrade -- residualNames is already the
                // full stillUnresolved set, unchanged above.
            }

            foreach (var unresolvedName in residualNames)
            {
                var fallbackCard = await fallbackStrategy(unresolvedName, cancellationToken).ConfigureAwait(false);
                if (fallbackCard is null)
                {
                    continue;
                }

                oracleNameMap[unresolvedName] = fallbackCard.Name;
                resolved[unresolvedName] = new ScryfallReferenceResolution(
                    unresolvedName,
                    fallbackCard,
                    ScryfallCollectionProtocolBand.Fallback);
            }
        }
    }

    /// <summary>
    /// Match key for the second pass (ADR 0004 --
    /// <c>docs/decisions/0004-scryfall-batch-match-key-asymmetry.md</c>): trims, lowercases,
    /// DELETES (never space-replaces) punctuation so <c>"Smuggler's Copter"</c> keys identically to
    /// <c>"Smugglers Copter"</c> -- space-replacing (as <c>CardNormalizer</c> does) would leave
    /// <c>"smuggler s copter"</c> vs <c>"smugglers copter"</c>, still distinct. <c>/</c> is
    /// deliberately PRESERVED (not deleted, not collapsed with other punctuation) so a single-slash
    /// DFC name (<c>"a / b"</c>) and its double-slash card (<c>"a // b"</c>) remain distinct keys and
    /// the DFC fallback path is unchanged. <c>CardNormalizer.Normalize</c> is deliberately NOT reused
    /// here: it truncates at the first DFC separator, so both slash forms would collapse to the same
    /// key and the H2 lock test would break.
    /// </summary>
    private static string BatchMatchKey(string name)
    {
        var key = name.Trim().ToLowerInvariant();
        key = BatchMatchKeyPunctuationRegex().Replace(key, string.Empty);
        key = BatchMatchKeyMultiSpaceRegex().Replace(key, " ").Trim();
        return key;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}\s/]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex BatchMatchKeyPunctuationRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex BatchMatchKeyMultiSpaceRegex();
}
