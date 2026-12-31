using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Integration;

/// <summary>
/// Fetches and caches combo data from the Commander Spellbook backend API.
/// </summary>
public sealed class CommanderSpellbookService : ICommanderSpellbookService, ICompleteComboLookup
{
    /// <summary>Maximum number of included combos returned.</summary>
    public const int MaxIncluded = 20;
    private const int MaxAlmostIncluded = 15;
    private const int MaxPages = 20;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private readonly ICommanderSpellbookCache _memoryCache;
    private readonly ICanonicalCardNameResolver _canonicalCardNameResolver;
    private readonly ILogger _logger;
    private readonly Func<string, CancellationToken, Task<string?>> _postJsonAsync;
    private readonly Func<string, int, int, CancellationToken, Task<string?>>? _postPageJsonAsync;
    private readonly bool _includeAgentDetail;
    private readonly IReadOnlyList<IReadOnlyList<string>>? _proofTargets;

    /// <summary>Creates the service over a typed cache, name resolver and Spellbook POST delegate.</summary>
    /// <param name="memoryCache">Typed cache with absolute expiration.</param>
    /// <param name="canonicalCardNameResolver">Resolves card names to canonical Scryfall names.</param>
    /// <param name="postJsonAsync">Posts a request body to Spellbook and returns the response JSON.</param>
    /// <param name="logger">Optional logger; defaults to a no-op logger.</param>
    /// <param name="includeAgentDetail">Whether parsed combos carry agent inventory detail.</param>
    /// <param name="proofTargets">Sealed package entry names, or null to use the standard lookup.</param>
    /// <param name="postPageJsonAsync">Posts the same body with the next page limit and offset.</param>
    public CommanderSpellbookService(
        ICommanderSpellbookCache memoryCache,
        ICanonicalCardNameResolver canonicalCardNameResolver,
        Func<string, CancellationToken, Task<string?>> postJsonAsync,
        ILogger? logger = null,
        bool includeAgentDetail = false,
        IReadOnlyList<IReadOnlyList<string>>? proofTargets = null,
        Func<string, int, int, CancellationToken, Task<string?>>? postPageJsonAsync = null)
    {
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(canonicalCardNameResolver);
        ArgumentNullException.ThrowIfNull(postJsonAsync);
        _memoryCache = memoryCache;
        _canonicalCardNameResolver = canonicalCardNameResolver;
        _logger = logger ?? NullLogger.Instance;
        _postJsonAsync = postJsonAsync;
        _postPageJsonAsync = postPageJsonAsync;
        _includeAgentDetail = includeAgentDetail;
        _proofTargets = proofTargets;
    }

    /// <inheritdoc/>
    public Task<CommanderSpellbookResult?> FindCombosAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default) =>
        FindCombosAsync(entries, cancellationToken, hasAmbiguousIdentity: false);

    /// <summary>Looks up combos and accounts for ambiguous deck identities when collecting proof.</summary>
    /// <param name="entries">The deck entries to submit.</param>
    /// <param name="cancellationToken">The caller's cancellation token.</param>
    /// <param name="hasAmbiguousIdentity">Whether distinct deck names resolved to the same card ID.</param>
    public Task<CommanderSpellbookResult?> FindCombosAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken,
        bool hasAmbiguousIdentity) =>
        FindCombosCoreAsync(entries, cancellationToken, hasAmbiguousIdentity, complete: false);

    /// <inheritdoc />
    public Task<CommanderSpellbookResult?> FindAllCombosAsync(
        IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default) =>
        _proofTargets is null
            ? FindCombosCoreAsync(entries, cancellationToken, hasAmbiguousIdentity: false, complete: true)
            : Task.FromResult<CommanderSpellbookResult?>(null);

    private async Task<CommanderSpellbookResult?> FindCombosCoreAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken,
        bool hasAmbiguousIdentity,
        bool complete)
    {
        HashSet<SpellbookScanFailure>? scanFailures = null;
        Dictionary<string, string>? pendingCanonicalNames = null;
        if (_proofTargets is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            scanFailures = [];
            if (hasAmbiguousIdentity)
            {
                scanFailures.Add(SpellbookScanFailure.AmbiguousIdentity);
            }

            pendingCanonicalNames = new(StringComparer.Ordinal);
        }

        var commanders = entries
            .Where(e => string.Equals(e.Board, "commander", StringComparison.OrdinalIgnoreCase))
            .Select(e => ToSpellbookName(e.Name))
            .ToList();

        var main = entries
            .Where(e => string.Equals(e.Board, "mainboard", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(e.Board, "commander", StringComparison.OrdinalIgnoreCase))
            .Select(e => ToSpellbookName(e.Name))
            .ToList();

        if (main.Count == 0)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> sentNames;
        try
        {
            if (complete)
            {
                // Why: Complete lookups already receive official Scryfall names.
                cancellationToken.ThrowIfCancellationRequested();
                sentNames = main.Distinct(StringComparer.Ordinal)
                    .ToDictionary(name => name, DropRepeatedFaces, StringComparer.Ordinal);
            }
            else
            {
                sentNames = await ResolveSentNamesAsync(main, cancellationToken, scanFailures, pendingCanonicalNames)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (scanFailures is null && cancellationToken.IsCancellationRequested)
        {
            // Why: Caller cancellation returns null, as it already does during the Spellbook POST.
            return null;
        }
        List<string> RemapNames(IEnumerable<string> names) => names
            .Select(n => sentNames.TryGetValue(n, out var sentName) && !string.IsNullOrWhiteSpace(sentName) ? sentName : n)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        commanders = RemapNames(commanders);
        main = RemapNames(main);

        // Why: Results depend on sent names, so aliases share cached results and resolved calls bypass fail-open entries.
        var cachePrefix = complete ? "spellbook-complete" : "spellbook";
        var cacheKey = $"{cachePrefix}:{_includeAgentDetail}:{string.Join("|", commanders)}::{string.Join("|", main)}";
        if (scanFailures is null && _memoryCache.TryGetValue<CommanderSpellbookResult>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        IReadOnlyList<SpellbookSubmittedCard>? submission = null;
        SpellbookSubmissionFailure? coverageFailure = null;
        string? requestHash = null;
        string requestBody;
        if (scanFailures is null)
        {
            requestBody = BuildRequestJson(commanders, main);
        }
        else
        {
            // Why: Coverage and the wire body must use the same quantities and zone assignments.
            (submission, coverageFailure) = BuildSubmission(entries, sentNames, commanders);
            var requestBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                commanders = submission.Where(card => card.Zone == "commanders")
                    .Select(card => new { card = card.Name, quantity = card.Quantity }),
                main = submission.Where(card => card.Zone == "main")
                    .Select(card => new { card = card.Name, quantity = card.Quantity }),
            });
            requestHash = Convert.ToHexStringLower(SHA256.HashData(requestBytes));
            requestBody = Encoding.UTF8.GetString(requestBytes);
        }

        if (complete)
        {
            var completeResult = await ReadAllPagesAsync(requestBody, main, cancellationToken).ConfigureAwait(false);
            if (completeResult is not null)
            {
                _memoryCache.Set(cacheKey, completeResult, CacheDuration);
            }

            return completeResult;
        }

        string? responseJson;
        try
        {
            responseJson = await _postJsonAsync(requestBody, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (scanFailures is not null)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Commander Spellbook API call failed; continuing without combo data.");
            return null;
        }

        if (scanFailures is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (string.IsNullOrWhiteSpace(responseJson))
        {
            return null;
        }

        CommanderSpellbookResult? result;
        try
        {
            if (scanFailures is null)
            {
                result = ParseResponse(responseJson, main, _includeAgentDetail);
            }
            else
            {
                var candidates = new List<SpellbookProofCandidate>();
                result = ParseResponseCore(responseJson, main, _includeAgentDetail, cancellationToken,
                    submission, _proofTargets, scanFailures, candidates);
                if (result is not null)
                {
                    result = result with
                    {
                        Proof = new CommanderSpellbookProof
                        {
                            RequestHash = requestHash!,
                            Submission = submission!,
                            HasFullCoverage = coverageFailure is null,
                            CoverageFailure = coverageFailure,
                            ScanState = scanFailures.Count == 0 ? SpellbookScanState.Complete : SpellbookScanState.Incomplete,
                            ScanFailures = scanFailures.ToArray(),
                            // Why: Rows cannot witness a package when the submitted deck identity is ambiguous.
                            Candidates = hasAmbiguousIdentity ? [] : candidates.ToArray(),
                        },
                    };
                }
            }
        }
        catch (OperationCanceledException) when (scanFailures is not null)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse Commander Spellbook response; continuing without combo data.");
            return null;
        }

        if (pendingCanonicalNames is not null)
        {
            // Why: A cancelled proof scan must leave the caches untouched.
            cancellationToken.ThrowIfCancellationRequested();
            if (!hasAmbiguousIdentity)
            {
                foreach (var (key, canonical) in pendingCanonicalNames)
                {
                    _memoryCache.Set(key, canonical, CacheDuration);
                }
            }
        }
        else if (result is not null)
        {
            _memoryCache.Set(cacheKey, result, CacheDuration);
        }

        return result;
    }

    private async Task<CommanderSpellbookResult?> ReadAllPagesAsync(
        string requestBody, IReadOnlyList<string> deckCardNames, CancellationToken cancellationToken)
    {
        var included = new List<SpellbookCombo>();
        var almostIncluded = new List<SpellbookAlmostCombo>();
        var includedIds = new HashSet<string>(StringComparer.Ordinal);
        var almostIncludedIds = new HashSet<string>(StringComparer.Ordinal);
        var includedScanComplete = true;
        int limit = 0;
        int offset = 0;

        try
        {
            for (int pageNumber = 0; pageNumber < MaxPages; pageNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var json = pageNumber == 0
                    ? await _postJsonAsync(requestBody, cancellationToken).ConfigureAwait(false)
                    : await _postPageJsonAsync!(requestBody, limit, offset, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return null;
                }

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var page = ParseResponseCore(root, deckCardNames, _includeAgentDetail, cancellationToken,
                    null, null, null, null, includedIds, almostIncludedIds);
                if (page is null)
                {
                    return null;
                }

                included.AddRange(page.IncludedCombos);
                almostIncluded.AddRange(page.AlmostIncludedCombos);
                includedScanComplete &= page.IncludedComboScanComplete == true;
                if (!root.TryGetProperty("next", out var next) || next.ValueKind == JsonValueKind.Null)
                {
                    return new CommanderSpellbookResult(included.ToArray(), almostIncluded.ToArray())
                    {
                        IncludedComboScanComplete = includedScanComplete,
                        Truncation = new SpellbookResultTruncation
                        {
                            IncludedTotal = _includeAgentDetail ? included.Count : null,
                            IncludedReturned = included.Count,
                            AlmostTotal = _includeAgentDetail ? almostIncluded.Count : null,
                            AlmostReturned = almostIncluded.Count,
                        },
                    };
                }

                if (_postPageJsonAsync is null || !TryReadNextPage(next, offset, out limit, out offset))
                {
                    return null;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Commander Spellbook paged lookup failed; continuing without combo data.");
        }

        return null;
    }

    private static bool TryReadNextPage(JsonElement next, int currentOffset, out int limit, out int offset)
    {
        limit = offset = 0;
        if (next.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(new Uri(CommanderSpellbookTransport.ApiUrl), next.GetString(), out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        // Why: Page links supply pagination values. The transport owns the destination.
        var query = HttpUtility.ParseQueryString(uri.Query);
        return int.TryParse(query["limit"], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out limit) && limit > 0
            && int.TryParse(query["offset"], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out offset) && offset > currentOffset;
    }

    private async Task<IReadOnlyDictionary<string, string>> ResolveSentNamesAsync(
        IReadOnlyList<string> main,
        CancellationToken cancellationToken,
        HashSet<SpellbookScanFailure>? scanFailures,
        Dictionary<string, string>? pendingCanonicalNames)
    {
        var names = main.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var misses = new List<string>();
        foreach (var name in names)
        {
            // Why: Per-name entries let decks that differ by a few cards (Cut Lab decide) reuse earlier resolutions instead of calling Scryfall.
            // Why: A proof lookup retries negative name-cache entries.
            if (_memoryCache.TryGetValue<string>(CanonicalNameCacheKey(name), out var canonical)
                && (scanFailures is null || !string.IsNullOrWhiteSpace(canonical)))
            {
                if (!string.IsNullOrEmpty(canonical))
                {
                    result[name] = canonical;
                }
            }
            else
            {
                misses.Add(name);
            }
        }

        if (misses.Count == 0)
        {
            return result;
        }

        try
        {
            var resolved = await _canonicalCardNameResolver.ResolveCanonicalNamesAsync(misses, cancellationToken).ConfigureAwait(false);
            foreach (var name in misses)
            {
                resolved.TryGetValue(name, out var canonical);
                var cacheKey = CanonicalNameCacheKey(name);
                if (pendingCanonicalNames is null)
                {
                    _memoryCache.Set(cacheKey, canonical ?? string.Empty, CacheDuration);
                }
                else
                {
                    pendingCanonicalNames[cacheKey] = canonical ?? string.Empty;
                }

                if (!string.IsNullOrEmpty(canonical))
                {
                    result[name] = canonical;
                }

                if (scanFailures is not null && !string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(canonical))
                {
                    scanFailures.Add(SpellbookScanFailure.UnresolvedName);
                }
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            scanFailures?.Add(SpellbookScanFailure.ResolverFailure);
            // Why: A Scryfall outage must not hide combos; null still means Spellbook is unavailable.
            _logger.LogWarning(ex, "Card-name canonicalization failed; sending {CardCount} Commander Spellbook names unresolved.", misses.Count);
            return result;
        }
    }

    private static (IReadOnlyList<SpellbookSubmittedCard> Cards, SpellbookSubmissionFailure? Failure) BuildSubmission(
        IReadOnlyList<DeckEntry> entries, IReadOnlyDictionary<string, string> sentNames, IReadOnlyList<string> commanders)
    {
        var names = StringComparer.OrdinalIgnoreCase;
        var main = new Dictionary<string, List<DeckEntry>>(names);
        var command = new Dictionary<string, List<DeckEntry>>(names);
        SpellbookSubmissionFailure? failure = null;
        foreach (var entry in entries)
        {
            var isCommander = names.Equals(entry.Board, "commander");
            if (!isCommander && !names.Equals(entry.Board, "mainboard"))
            {
                failure = SpellbookSubmissionFailure.UnrepresentableBoard;
                continue;
            }

            var name = ToSpellbookName(entry.Name);
            if (sentNames.TryGetValue(name, out var canonical) && !string.IsNullOrWhiteSpace(canonical))
            {
                name = canonical;
            }

            if (string.IsNullOrWhiteSpace(name) || (!isCommander && commanders.Contains(name, names)))
            {
                failure ??= SpellbookSubmissionFailure.EntryNotSent;
                continue;
            }

            var zone = isCommander ? command : main;
            if (!zone.TryGetValue(name, out var sources))
            {
                sources = [];
                zone.Add(name, sources);
            }

            sources.Add(entry);
        }

        IEnumerable<SpellbookSubmittedCard> Cards(Dictionary<string, List<DeckEntry>> zone, string zoneName) =>
            zone.OrderBy(pair => pair.Key, names).Select(pair => new SpellbookSubmittedCard
            {
                Name = pair.Key,
                Zone = zoneName,
                Quantity = pair.Value.Sum(entry => entry.Quantity),
                EntryNames = pair.Value.Select(entry => entry.Name).Distinct(names).ToArray(),
            });

        return (Cards(command, "commanders").Concat(Cards(main, "main")).ToArray(), failure);
    }

    internal static string BuildRequestJson(IReadOnlyList<string> commanders, IReadOnlyList<string> main)
    {
        var obj = new
        {
            commanders = commanders.Select(n => new { card = n, quantity = 1 }).ToList(),
            main = main.Where(n => !commanders.Contains(n, StringComparer.OrdinalIgnoreCase))
                       .Select(n => new { card = n, quantity = 1 })
                       .ToList()
        };
        return JsonSerializer.Serialize(obj);
    }

    private static string CanonicalNameCacheKey(string name) => "spellbook-canonical-name:" + name.ToUpperInvariant();

    private static string ToSpellbookName(string name)
    {
        // Why: Spellbook uses the same combined face-name form as Scryfall.
        // Why: Core cannot reference the Web resolver; this mirrors ScryfallCardResolver.NormalizeForScryfall.
        return name.Trim().Replace(" / ", " // ");
    }

    private static string DropRepeatedFaces(string name)
    {
        // Why: Scryfall repeats faces on some printings, but Spellbook expects each face once.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return string.Join(" // ", name.Split(" // ").Where(seen.Add));
    }

    /// <summary>Parses combos while preserving Spellbook's original card names.</summary>
    /// <param name="json">The Spellbook response JSON.</param>
    /// <param name="deckCardNames">Raw owned card names, normalized internally with <see cref="CardNormalizer.Normalize"/>.</param>
    /// <param name="includeAgentDetail">Whether to build inventory details and count variants beyond the display caps.</param>
    internal static CommanderSpellbookResult? ParseResponse(
        string json, IReadOnlyList<string> deckCardNames, bool includeAgentDetail = false) =>
        ParseResponseCore(json, deckCardNames, includeAgentDetail, CancellationToken.None, null, null, null, null);

    private static CommanderSpellbookResult? ParseResponseCore(
        string json, IReadOnlyList<string> deckCardNames, bool includeAgentDetail, CancellationToken cancellationToken,
        IReadOnlyList<SpellbookSubmittedCard>? submission, IReadOnlyList<IReadOnlyList<string>>? proofTargets,
        HashSet<SpellbookScanFailure>? scanFailures, List<SpellbookProofCandidate>? candidates)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var doc = JsonDocument.Parse(json);
        return ParseResponseCore(doc.RootElement, deckCardNames, includeAgentDetail, cancellationToken,
            submission, proofTargets, scanFailures, candidates);
    }

    private static CommanderSpellbookResult? ParseResponseCore(
        JsonElement root, IReadOnlyList<string> deckCardNames, bool includeAgentDetail, CancellationToken cancellationToken,
        IReadOnlyList<SpellbookSubmittedCard>? submission, IReadOnlyList<IReadOnlyList<string>>? proofTargets,
        HashSet<SpellbookScanFailure>? scanFailures, List<SpellbookProofCandidate>? candidates,
        HashSet<string>? includedIds = null, HashSet<string>? almostIncludedIds = null)
    {
        var deckCardKeys = new HashSet<string>(deckCardNames.Select(CardNormalizer.Normalize), StringComparer.Ordinal);
        cancellationToken.ThrowIfCancellationRequested();
        var results = default(JsonElement);
        var hasResults = (scanFailures is null || root.ValueKind == JsonValueKind.Object)
            && root.TryGetProperty("results", out results);
        if ((!hasResults && scanFailures is null)
            || (includedIds is not null && (results.ValueKind != JsonValueKind.Object
                || !results.TryGetProperty("included", out var completeBucket) || completeBucket.ValueKind != JsonValueKind.Array)))
        {
            return null;
        }

        var hasNext = false;
        // Why: Proof scans read one page and need paging information to know whether it is the last.
        if (scanFailures is not null && root.ValueKind == JsonValueKind.Object)
        {
            if (!root.TryGetProperty("next", out var next))
            {
                scanFailures.Add(SpellbookScanFailure.PaginationUnknown);
            }
            else if (next.ValueKind != JsonValueKind.Null)
            {
                scanFailures.Add(SpellbookScanFailure.MoreResults);
                hasNext = true;
            }
        }
        else if (scanFailures is null && includedIds is null)
        {
            hasNext = root.TryGetProperty("next", out var next)
                && next.ValueKind != JsonValueKind.Null;
        }

        var twoCardCombos = new List<TwoCardCombo>();
        var entryNames = submission?.ToDictionary(card => card.Name, card => card.EntryNames, StringComparer.OrdinalIgnoreCase);
        if (scanFailures is not null && results.ValueKind != JsonValueKind.Object)
        {
            results = default;
        }

        if (scanFailures is not null && (results.ValueKind != JsonValueKind.Object
            || !results.TryGetProperty("included", out var bucket) || bucket.ValueKind != JsonValueKind.Array))
        {
            scanFailures.Add(SpellbookScanFailure.MissingBucket);
        }

        var includedScanComplete = true;
        var (included, includedTotal) = ParseCappedVariants<SpellbookCombo>(
            results, "included", includedIds is null ? MaxIncluded : null, includeAgentDetail, scanPastCap: true,
            (variant, includeDisplayDetails) => scanFailures is null
                ? ParseIncludedVariant(variant, includeDisplayDetails)
                : ParseProofVariant(variant, includeDisplayDetails, includeAgentDetail, twoCardCombos,
                    entryNames!, proofTargets!, scanFailures, candidates!, ref includedScanComplete), cancellationToken, includedIds);
        var malformedAlmost = false;
        var (almostIncluded, almostTotal) = ParseCappedVariants<SpellbookAlmostCombo>(
            results, "almostIncluded", almostIncludedIds is null ? MaxAlmostIncluded : null, includeAgentDetail,
            scanPastCap: includeAgentDetail || scanFailures is not null,
            (variant, includeDisplayDetails) =>
            {
                var eligible = false;
                try
                {
                    var parsed = ParseAlmostVariant(variant, deckCardKeys, includeDisplayDetails, includeAgentDetail,
                        proofMode: scanFailures is not null, out var malformed, out eligible);
                    malformedAlmost |= scanFailures is not null && malformed;
                    return parsed;
                }
                catch (Exception ex) when (scanFailures is not null && ex is not OperationCanceledException)
                {
                    malformedAlmost = true;
                    // Why: Invalid overflow details do not erase an already established display cut.
                    return (!includeDisplayDetails && eligible, null);
                }
            }, cancellationToken, almostIncludedIds);
        cancellationToken.ThrowIfCancellationRequested();

        // Why: Preserve a proven display cut while tracking malformed rows separately from the included scan.
        return new CommanderSpellbookResult(included,
            malformedAlmost ? new IncompleteAlmostIncludedCombos(almostIncluded) : almostIncluded)
        {
            Truncation = new SpellbookResultTruncation
            {
                IncludedTotal = includedTotal,
                IncludedReturned = included.Length,
                // Why: A skipped malformed row leaves the total unknown unless read rows already establish a display cut.
                AlmostTotal = malformedAlmost && almostTotal == almostIncluded.Length ? null : almostTotal,
                AlmostReturned = almostIncluded.Length,
            },
            IncludedComboScanComplete = hasNext ? false
                : results.ValueKind == JsonValueKind.Object
                    && results.TryGetProperty("included", out var includedArray) && includedArray.ValueKind == JsonValueKind.Array
                    ? includedScanComplete
                    : null,
            TwoCardCombos = twoCardCombos,
        };

        (bool Eligible, SpellbookCombo? Combo) ParseIncludedVariant(JsonElement variant, bool includeDisplayDetails)
        {
            try
            {
                return ParseVariant(variant, includeDisplayDetails, includeAgentDetail, twoCardCombos,
                    ref includedScanComplete);
            }
            catch (InvalidOperationException) when (!includeDisplayDetails)
            {
                includedScanComplete = false;
                // Keep counting unclassifiable variants toward the agent's possible total.
                return (true, null);
            }
        }
    }

    /// <summary>Gets whether proof-mode parsing skipped a malformed almost-included row.</summary>
    public static bool HasMalformedAlmostIncludedRows(CommanderSpellbookResult result) =>
        result.AlmostIncludedCombos is IncompleteAlmostIncludedCombos;

    private sealed class IncompleteAlmostIncludedCombos(SpellbookAlmostCombo[] combos)
        : System.Collections.ObjectModel.ReadOnlyCollection<SpellbookAlmostCombo>(combos)
    {
    }

    private static (T[] Returned, int? Total) ParseCappedVariants<T>(
        JsonElement results,
        string propertyName,
        int? cap,
        bool includeAgentDetail,
        bool scanPastCap,
        Func<JsonElement, bool, (bool Eligible, T? Combo)> parse,
        CancellationToken cancellationToken, HashSet<string>? ids) where T : class
    {
        if (results.ValueKind == JsonValueKind.Undefined
            || !results.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return ([], null);
        }

        var returned = new List<T>(cap ?? array.GetArrayLength());
        var total = 0;
        foreach (var variant in array.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var includeDisplayDetails = cap is null || returned.Count < cap.Value;
            if (!includeDisplayDetails && !scanPastCap)
            {
                break;
            }

            try
            {
                var (eligible, combo) = parse(variant, includeDisplayDetails);
                if (includeAgentDetail && eligible)
                {
                    total++;
                }

                if (combo is not null && (ids is null || KeepComboId(variant, ids)))
                {
                    returned.Add(combo);
                }
            }
            catch (InvalidOperationException) when (!includeDisplayDetails)
            {
                // A malformed JSON value can prevent us from determining eligibility past the cap.
                if (includeAgentDetail)
                {
                    total++;
                }
            }
        }

        return (returned.ToArray(), includeAgentDetail ? total : null);
    }

    private static bool KeepComboId(JsonElement variant, HashSet<string> ids)
    {
        if (!variant.TryGetProperty("id", out var id))
        {
            return true;
        }

        var value = id.ValueKind switch
        {
            JsonValueKind.String => id.GetString(),
            JsonValueKind.Number => id.GetRawText(),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) || ids.Add(value);
    }

    private static (bool Eligible, SpellbookCombo? Combo) ParseProofVariant(
        JsonElement variant, bool includeDisplayDetails, bool includeAgentDetail, List<TwoCardCombo> twoCardCombos,
        IReadOnlyDictionary<string, IReadOnlyList<string>> entryNames, IReadOnlyList<IReadOnlyList<string>> proofTargets,
        HashSet<SpellbookScanFailure> failures, List<SpellbookProofCandidate> candidates, ref bool scanComplete)
    {
        try
        {
            var valid = ValidateProofRow(variant, failures);
            if (!valid)
            {
                scanComplete = false;
                failures.Add(SpellbookScanFailure.MalformedRow);
            }

            var display = ParseVariant(variant, includeDisplayDetails, includeAgentDetail, twoCardCombos,
                ref scanComplete, proofMode: true);
            if (!valid)
            {
                return display;
            }

            // Why: A row can lack display details past the cap and still affect proof completeness.
            var hasUsableResults = display.Eligible || ExtractResults(variant, proofMode: true).Count > 0;
            if (!hasUsableResults)
            {
                scanComplete = false;
                failures.Add(SpellbookScanFailure.MalformedRow);
            }

            var mapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pieceNames = new List<IReadOnlyList<string>>();
            var allBound = true;
            foreach (var piece in variant.GetProperty("uses").EnumerateArray())
            {
                var name = piece.GetProperty("card").GetProperty("name").GetString()!;
                if (entryNames.TryGetValue(name, out var names))
                {
                    mapped.UnionWith(names);
                    pieceNames.Add(names);
                }
                else
                {
                    failures.Add(SpellbookScanFailure.UnboundName);
                    allBound = false;
                }
            }

            if (!allBound || mapped.Count == 0 || !hasUsableResults)
            {
                return display;
            }

            var hasSharedName = pieceNames.Any(names => names.Count > 1);
            SpellbookCombo? detail = includeAgentDetail ? display.Combo : null;
            for (var index = 0; index < proofTargets.Count; index++)
            {
                if (hasSharedName
                    ? CouldMatchTarget(mapped, pieceNames, proofTargets[index])
                    : mapped.SetEquals(proofTargets[index]))
                {
                    // Why: Only matching rows need uncapped inventory detail.
                    var detailScanComplete = true;
                    detail ??= ParseVariant(variant, includeDisplayDetails: true, includeAgentDetail: true,
                        twoCardCombos: null, scanComplete: ref detailScanComplete, proofMode: true).Combo;
                    if (detail is null)
                    {
                        scanComplete = false;
                        failures.Add(SpellbookScanFailure.MalformedRow);
                        break;
                    }

                    candidates.Add(new SpellbookProofCandidate { TargetIndex = index, Combo = detail });
                }
            }

            return display;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Why: Ill-typed included rows must not hide subsequent evidence or count toward display truncation.
            scanComplete = false;
            failures.Add(SpellbookScanFailure.MalformedRow);
            return (false, null);
        }
    }

    private static bool CouldMatchTarget(HashSet<string> mapped, IReadOnlyList<IReadOnlyList<string>> pieceNames,
        IReadOnlyList<string> target)
    {
        var names = new HashSet<string>(target, StringComparer.OrdinalIgnoreCase);
        // Why: A shared piece can supply several target names, but every piece must supply at least one.
        return mapped.IsSupersetOf(names) && pieceNames.All(choices => choices.Any(names.Contains));
    }

    private static bool ValidateProofRow(JsonElement variant, HashSet<SpellbookScanFailure> failures)
    {
        if (variant.ValueKind != JsonValueKind.Object
            || !variant.TryGetProperty("uses", out var uses) || uses.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var valid = uses.GetArrayLength() > 0;
        foreach (var piece in uses.EnumerateArray())
        {
            if (piece.ValueKind != JsonValueKind.Object)
            {
                valid = false;
                continue;
            }

            if (!piece.TryGetProperty("card", out var card) || ReadText(card, "name") is null)
            {
                failures.Add(SpellbookScanFailure.DroppedPiece);
                valid = false;
            }

            valid &= ReadCount(piece, "quantity") is > 0
                && piece.TryGetProperty("mustBeCommander", out var flag)
                && flag.ValueKind is JsonValueKind.True or JsonValueKind.False;
        }

        return valid && variant.TryGetProperty("requires", out var requirements)
            && requirements.ValueKind == JsonValueKind.Array
            && requirements.EnumerateArray().All(requirement =>
                requirement.ValueKind == JsonValueKind.Object
                && ReadCount(requirement, "quantity") is > 0
                && requirement.TryGetProperty("template", out var template)
                && template.ValueKind == JsonValueKind.Object
                && ReadText(template, "name") is not null);
    }

    private static (bool Eligible, SpellbookCombo? Combo) ParseVariant(
        JsonElement variant, bool includeDisplayDetails, bool includeAgentDetail, List<TwoCardCombo>? twoCardCombos,
        ref bool scanComplete, bool proofMode = false)
    {
        var cards = ExtractCardNames(variant);
        if (cards.Count <= 2 && (!variant.TryGetProperty("uses", out var uses)
            || uses.ValueKind != JsonValueKind.Array || uses.GetArrayLength() != cards.Count))
        {
            scanComplete = false;
        }

        if (!includeDisplayDetails && !includeAgentDetail && cards.Count != 2)
        {
            return (false, null);
        }

        var results = ExtractResults(variant, proofMode);
        if (cards.Count == 2 && results.Count == 0)
        {
            scanComplete = false;
        }

        if (cards.Count == 0 || results.Count == 0)
        {
            return (false, null);
        }

        // Why: Bracket analysis needs every eligible two-card combo, even when display details are capped.
        if (!includeDisplayDetails)
        {
            if (cards.Count == 2
                && ExtractTemplateRequirements(variant, includeInventoryDetails: false).Requirements.Count == 0)
            {
                twoCardCombos?.Add(new TwoCardCombo(cards, results));
            }

            return (true, null);
        }

        var instructions = ExtractInstructions(variant);
        // Top-level ranking scalars (popularity, manaValueNeeded). Use TryGetInt32
        // (NOT GetInt32) — GetInt32 throws on a decimal or out-of-Int32-range JSON
        // number even when ValueKind==Number. TryGetInt32 returns false → null, so a
        // malformed/absent value degrades to null and never fails the whole result.
        int? popularity = variant.TryGetProperty("popularity", out var pop)
            && pop.ValueKind == JsonValueKind.Number
            && pop.TryGetInt32(out var popVal)
            ? popVal
            : null;

        int? manaValueNeeded = variant.TryGetProperty("manaValueNeeded", out var mv)
            && mv.ValueKind == JsonValueKind.Number
            && mv.TryGetInt32(out var mvVal)
            ? mvVal
            : null;

        var (requirements, inventoryNames, hasDependencies) = ExtractTemplateRequirements(
            variant, includeInventoryDetails: includeAgentDetail);
        var combo = new SpellbookCombo(cards, results, instructions, popularity, manaValueNeeded)
        {
            InventoryDetails = includeAgentDetail ? ExtractInventoryDetails(variant, inventoryNames, hasDependencies) : null,
            TemplateRequirements = requirements,
        };
        if (SpellbookTwoCardCombos.CreateIfTwoCard(combo) is { } twoCardCombo)
        {
            twoCardCombos?.Add(twoCardCombo);
        }

        return (true, combo);
    }

    private static (IReadOnlyList<SpellbookTemplateRequirement> Requirements, IReadOnlyList<string> InventoryNames,
        bool HasDependencies) ExtractTemplateRequirements(JsonElement variant, bool includeInventoryDetails)
    {
        if (!variant.TryGetProperty("requires", out var requires) || requires.ValueKind != JsonValueKind.Array)
        {
            return ([], [], false);
        }

        var requirements = new List<SpellbookTemplateRequirement>(requires.GetArrayLength());
        var inventoryNames = includeInventoryDetails ? new List<string>() : null;
        foreach (var requirement in requires.EnumerateArray())
        {
            var template = requirement.ValueKind == JsonValueKind.Object
                && requirement.TryGetProperty("template", out var value) ? value : default;

            // Why: Bracket counts positive quantities, while agent inventory records every dependency.
            var quantity = ReadQuantity(requirement);
            if (quantity > 0)
            {
                requirements.Add(new SpellbookTemplateRequirement(ReadTemplateName(template), quantity));
            }

            if (inventoryNames is not null && (ReadText(template, "name") ?? ReadId(template, "id")) is { } name)
            {
                inventoryNames.Add(name);
            }
        }

        return (requirements, inventoryNames is null ? [] : inventoryNames.ToArray(), requires.GetArrayLength() > 0);
    }

    private static int ReadQuantity(JsonElement requirement) =>
        requirement.ValueKind == JsonValueKind.Object
        && requirement.TryGetProperty("quantity", out var quantity)
        && quantity.ValueKind == JsonValueKind.Number
        && quantity.TryGetInt32(out var value)
            ? value
            : 1;

    private static string? ReadTemplateName(JsonElement template) =>
        template.ValueKind == JsonValueKind.Object
        && template.TryGetProperty("name", out var name)
        && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    private static IReadOnlyList<string>? ExtractMissingCardIdentity(JsonElement variant, string missingCard)
    {
        if (!variant.TryGetProperty("uses", out var uses) || uses.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var use in uses.EnumerateArray())
        {
            if (use.TryGetProperty("card", out var card)
                && card.TryGetProperty("name", out var name)
                && string.Equals(name.GetString(), missingCard, StringComparison.OrdinalIgnoreCase)
                && card.TryGetProperty("identity", out var identity)
                && identity.ValueKind == JsonValueKind.String)
            {
                return ParseColorIdentity(identity.GetString());
            }
        }
        return null;
    }

    private static IReadOnlyList<string>? ParseColorIdentity(string? value)
    {
        if (value == "C")
        {
            return [];
        }
        return !string.IsNullOrEmpty(value) && value.All(color => "WUBRG".Contains(color))
            ? value.Select(color => color.ToString()).ToArray()
            : null;
    }

    private static (bool Eligible, SpellbookAlmostCombo? Combo) ParseAlmostVariant(
        JsonElement variant, HashSet<string> deckCardNames, bool includeDisplayDetails, bool includeAgentDetail,
        bool proofMode, out bool malformed, out bool eligible)
    {
        eligible = false;
        var allCards = ExtractCardNames(variant);
        var results = ExtractResults(variant, proofMode);
        // Why: The shared name extractor omits unnamed pieces for standard lookups.
        malformed = allCards.Count == 0 || results.Count == 0
            || (proofMode && allCards.Count != variant.GetProperty("uses").GetArrayLength());
        if (malformed)
        {
            return (false, null);
        }

        var missing = new List<string>();
        var inDeck = new List<string>();
        foreach (var card in allCards)
        {
            var destination = deckCardNames.Contains(CardNormalizer.Normalize(card)) ? inDeck : missing;
            destination.Add(card);
        }

        // Only include if exactly one card is missing (one card away)
        if (missing.Count != 1)
        {
            return (false, null);
        }

        eligible = true;
        if (!includeDisplayDetails && !proofMode)
        {
            return (true, null);
        }

        SpellbookComboInventory? inventoryDetails = null;
        if (includeAgentDetail)
        {
            var (_, inventoryNames, hasDependencies) = ExtractTemplateRequirements(variant, includeInventoryDetails: true);
            inventoryDetails = ExtractInventoryDetails(variant, inventoryNames, hasDependencies);
        }

        var combo = new SpellbookAlmostCombo(missing[0], inDeck, results, ExtractInstructions(variant))
        {
            InventoryDetails = inventoryDetails,
            MissingCardColorIdentity = ExtractMissingCardIdentity(variant, missing[0]),
            VariantColorIdentity = variant.TryGetProperty("identity", out var identity)
                && identity.ValueKind == JsonValueKind.String
                ? ParseColorIdentity(identity.GetString())
                : null,
        };
        return (true, includeDisplayDetails ? combo : null);
    }

    // Commander Spellbook variant shape notes for the deferred candidate-matching phase:
    // - `requires[]` is the template-slot list (for example `template.name`, `template.scryfallQuery`,
    //   and `template.scryfallApi` describe the "View N Cards" enumeration source for that slot).
    // - `of[].id` is the parent/grouping key for "variants of this combo".
    // - `includes[].id` records sub-combo composition and is distinct from `of`.
    // - `variantCount` is the sibling variant count for the same grouped combo.
    // - `popularity` is already parsed below and is the EDHREC deck-count source.
    // TODO(follow-on phase): requires/of/includes shape — see 110.1-RESEARCH.md §1b
    private static IReadOnlyList<string> ExtractCardNames(JsonElement variant)
    {
        if (!variant.TryGetProperty("uses", out var uses) || uses.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return uses.EnumerateArray()
            .Select(use => use.TryGetProperty("card", out var card)
                && card.TryGetProperty("name", out var name)
                ? name.GetString() ?? string.Empty
                : string.Empty)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
    }

    private static IReadOnlyList<string> ExtractResults(JsonElement variant, bool proofMode)
    {
        if (!variant.TryGetProperty("produces", out var produces) || produces.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        // Why: Guard ill-typed items only for proof lookups to preserve standard parsing behavior.
        return produces.EnumerateArray()
            .Select(p => (!proofMode || p.ValueKind == JsonValueKind.Object)
                && p.TryGetProperty("feature", out var feature)
                && (!proofMode || feature.ValueKind == JsonValueKind.Object)
                && feature.TryGetProperty("name", out var name)
                && (!proofMode || name.ValueKind == JsonValueKind.String)
                ? name.GetString() ?? string.Empty
                : string.Empty)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static SpellbookComboInventory ExtractInventoryDetails(
        JsonElement variant, IReadOnlyList<string> requiredTemplates, bool hasTemplateDependencies) =>
        new()
        {
            Id = ReadId(variant, "id") ?? string.Empty,
            Groups = ReadComboLinks(variant, "of"),
            Dependencies = ReadComboLinks(variant, "includes"),
            Pieces = ReadArray(variant, "uses").Where(use =>
                    use.ValueKind == JsonValueKind.Object && use.TryGetProperty("card", out var card)
                    && ReadText(card, "name") is not null)
                .Select(ReadInventoryPiece).ToArray(),
            Prerequisites = new[]
                {
                    ReadText(variant, "easyPrerequisites"),
                    ReadText(variant, "notablePrerequisites"),
                }
                .OfType<string>().Select(ProviderTextExcerpt.From).ToArray(),
            ManaNeeded = ReadText(variant, "manaNeeded"),
            ManaValueNeeded = ReadCount(variant, "manaValueNeeded"),
            RequiredTemplates = requiredTemplates,
            HasTemplateDependencies = hasTemplateDependencies,
        };

    private static SpellbookComboPiece ReadInventoryPiece(JsonElement use)
    {
        var card = use.GetProperty("card");
        var quantity = ReadCount(use, "quantity");
        var cardStates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var zone in new[] { "battlefield", "exile", "library", "graveyard" })
        {
            if (ReadText(use, $"{zone}CardState") is { } state)
            {
                cardStates.Add(zone, state);
            }
        }

        return new SpellbookComboPiece
        {
            Name = card.GetProperty("name").GetString(),
            SourceCardId = ReadId(card, "id"),
            OracleId = Guid.TryParse(ReadText(card, "oracleId"), out var oracleId) ? oracleId : null,
            Quantity = quantity is > 0 ? quantity : null,
            ExecutionZones = use.TryGetProperty("zoneLocations", out var locations)
                && locations.ValueKind == JsonValueKind.Array
                ? ReadArray(use, "zoneLocations").Where(zone => zone.ValueKind == JsonValueKind.String)
                    .Select(zone => zone.GetString()!).ToArray()
                : null,
            CardStates = cardStates.Count > 0 ? cardStates : null,
            MustBeCommander = use.TryGetProperty("mustBeCommander", out var commander)
                && commander.ValueKind is JsonValueKind.True or JsonValueKind.False ? commander.GetBoolean() : null,
        };
    }

    private static IReadOnlyList<string> ReadComboLinks(JsonElement variant, string property) =>
        ReadArray(variant, property).Select(link => ReadId(link, "id")).OfType<string>().ToArray();

    private static IEnumerable<JsonElement> ReadArray(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : [];

    private static string? ReadId(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.Number
            ? value.GetRawText()
            : ReadText(element, property);

    private static int? ReadCount(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var count) ? count : null;

    private static string? ReadText(JsonElement element, string property)
    {
        var text = element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return text.Length > 300 ? text[..300].TrimEnd() + "…" : text;
    }

    private static string ExtractInstructions(JsonElement variant)
    {
        if (variant.TryGetProperty("description", out var desc))
        {
            var text = desc.GetString() ?? string.Empty;
            // Trim to first 300 chars to keep prompt size manageable
            return text.Length > 300 ? text[..300].TrimEnd() + "…" : text;
        }

        return string.Empty;
    }
}
