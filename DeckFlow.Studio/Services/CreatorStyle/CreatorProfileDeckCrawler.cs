using DeckFlow.Web.Services;
using System.Security.Cryptography;
using System.Text;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Services.CreatorStyle;

/// <summary>
/// Crawls creator-scoped Archidekt or Moxfield decks with a creator-level warm-cache short-circuit.
/// </summary>
public sealed class CreatorProfileDeckCrawler
{
    private const string ConfidenceMarker = "ok";

    private readonly IArchidektOwnerClient _archidektOwnerClient;
    private readonly IArchidektDeckImporter _archidektDeckImporter;
    private readonly IMoxfieldOwnerClient _moxfieldOwnerClient;
    private readonly IMoxfieldDeckImporter _moxfieldDeckImporter;
    private readonly MoxfieldRequestPacer _moxfieldPacer;
    private readonly ICreatorProfileSourceStore _profileSourceStore;
    private readonly ICreatorDeckCacheStore _deckCacheStore;
    private readonly ILogger<CreatorProfileDeckCrawler> _logger;
    private readonly TimeSpan _freshnessWindow;
    private readonly Func<DateTimeOffset> _nowUtc;
    private readonly TimeSpan _moxfieldImportTimeout;

    /// <summary>
    /// Creates a creator-profile deck crawler.
    /// </summary>
    public CreatorProfileDeckCrawler(
        IArchidektOwnerClient archidektOwnerClient,
        IArchidektDeckImporter archidektDeckImporter,
        IMoxfieldOwnerClient moxfieldOwnerClient,
        IMoxfieldDeckImporter moxfieldDeckImporter,
        MoxfieldRequestPacer moxfieldPacer,
        ICreatorProfileSourceStore profileSourceStore,
        ICreatorDeckCacheStore deckCacheStore,
        ILogger<CreatorProfileDeckCrawler>? logger = null,
        TimeSpan? freshnessWindow = null,
        Func<DateTimeOffset>? nowUtc = null,
        TimeSpan? moxfieldImportTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(archidektOwnerClient);
        ArgumentNullException.ThrowIfNull(archidektDeckImporter);
        ArgumentNullException.ThrowIfNull(moxfieldOwnerClient);
        ArgumentNullException.ThrowIfNull(moxfieldDeckImporter);
        ArgumentNullException.ThrowIfNull(moxfieldPacer);
        ArgumentNullException.ThrowIfNull(profileSourceStore);
        ArgumentNullException.ThrowIfNull(deckCacheStore);
        _archidektOwnerClient = archidektOwnerClient;
        _archidektDeckImporter = archidektDeckImporter;
        _moxfieldOwnerClient = moxfieldOwnerClient;
        _moxfieldDeckImporter = moxfieldDeckImporter;
        _moxfieldPacer = moxfieldPacer;
        _profileSourceStore = profileSourceStore;
        _deckCacheStore = deckCacheStore;
        _logger = logger ?? NullLogger<CreatorProfileDeckCrawler>.Instance;
        _freshnessWindow = freshnessWindow ?? TimeSpan.FromHours(24);
        _nowUtc = nowUtc ?? (() => DateTimeOffset.UtcNow);
        // Why: a tarpit must not indefinitely hold the process-wide Moxfield request gate.
        _moxfieldImportTimeout = moxfieldImportTimeout ?? TimeSpan.FromSeconds(60);
    }

    /// <summary>
    /// Crawls the creator's public Archidekt and Moxfield decks, using cached decks for fresh accounts.
    /// </summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="forceRefresh">When <see langword="true"/>, bypasses account freshness and re-imports listed decks.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The creator deck samples.</returns>
    public async Task<IReadOnlyList<CreatorDeckSample>> CrawlAsync(string creatorSlug, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        (CreatorProfileSource? source, IReadOnlyList<CreatorProfileAccount> accounts) =
            await PrepareAccountsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return Array.Empty<CreatorDeckSample>();
        }

        var memberships = await _deckCacheStore.GetMembershipsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        var samples = new List<CreatorDeckSample>();
        var sampledDecks = new HashSet<(string Platform, string DeckId)>();
        var refusedDeckIds = new HashSet<string>(StringComparer.Ordinal);
        var stampedAnyAccount = false;
        foreach (var account in accounts)
        {
            var ownedDeckIds = GetOwnedDeckIds(memberships, account);
            // Why: A preceding account can add a reusable row or prune its last membership.
            var cacheEntries = await _deckCacheStore.GetByCreatorAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
            var isFresh = account.LastCrawledUtc is { } stamp && (_nowUtc() - stamp) < _freshnessWindow;

            IReadOnlyList<CreatorDeckSample> accountSamples;
            if (!forceRefresh && isFresh)
            {
                _logger.LogDebug("Serving creator {CreatorSlug} account {AccountUsername} from warm cache.", creatorSlug, account.Username);
                accountSamples = RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source);
            }
            else
            {
                var platformRows = cacheEntries.Where(entry => entry.Platform == account.Platform).ToArray();
                var context = new AccountCrawlContext(source, account, platformRows, ownedDeckIds, refusedDeckIds, forceRefresh, cancellationToken);
                AccountCrawlResult crawl = account.Platform switch
                {
                    CreatorPlatforms.Moxfield => await CrawlMoxfieldAsync(context).ConfigureAwait(false),
                    CreatorPlatforms.Archidekt => await CrawlArchidektAsync(context).ConfigureAwait(false),
                    _ => throw new InvalidOperationException($"Unsupported creator platform '{account.Platform}'.")
                };

                accountSamples = crawl.Samples;
                if (crawl.ListingCompleted && !crawl.HasUncachedSample)
                {
                    await _profileSourceStore.SetAccountLastCrawledAsync(
                        creatorSlug, account.Platform, account.Username, _nowUtc(), cancellationToken).ConfigureAwait(false);
                    stampedAnyAccount = true;
                }
                else if (crawl.HasUncachedSample && isFresh)
                {
                    // Why: An uncached deck discovered by forced refresh must be retried on the next normal crawl.
                    await _profileSourceStore.SetAccountLastCrawledAsync(creatorSlug, account.Platform, account.Username, null, cancellationToken).ConfigureAwait(false);
                }
            }

            AppendUniqueSamples(accountSamples, account.Platform, sampledDecks, samples);
        }

        if (stampedAnyAccount)
        {
            await _profileSourceStore.SetLastCrawledAsync(creatorSlug, _nowUtc(), cancellationToken).ConfigureAwait(false);
        }

        return samples;
    }

    /// <summary>Serves the cached decks owned by the builder's current accounts.</summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cached samples, with each deck included once.</returns>
    public async Task<IReadOnlyList<CreatorDeckSample>> ServeCachedAsync(string creatorSlug, CancellationToken cancellationToken = default)
    {
        (CreatorProfileSource? source, IReadOnlyList<CreatorProfileAccount> accounts) =
            await PrepareAccountsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return Array.Empty<CreatorDeckSample>();
        }

        // Why: The removal has already committed, so ownership and cached rows can be read without refreshing any account.
        var memberships = await _deckCacheStore.GetMembershipsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        var cacheEntries = await _deckCacheStore.GetByCreatorAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        var samples = new List<CreatorDeckSample>();
        var sampledDecks = new HashSet<(string Platform, string DeckId)>();
        foreach (var account in accounts)
        {
            var ownedDeckIds = GetOwnedDeckIds(memberships, account);
            var accountSamples = RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source);
            AppendUniqueSamples(accountSamples, account.Platform, sampledDecks, samples);
        }

        return samples;
    }

    private async Task<(CreatorProfileSource? Source, IReadOnlyList<CreatorProfileAccount> Accounts)> PrepareAccountsAsync(
        string creatorSlug, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorSlug);

        var source = await _profileSourceStore.GetBySlugAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return (null, []);
        }

        // Why: Claiming legacy rows requires the primary account row, which listing accounts lazily creates.
        var accounts = await _profileSourceStore.ListAccountsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        var primary = accounts.FirstOrDefault(account => account.IsPrimary);
        if (primary is null)
        {
            return (null, []);
        }

        // Why: An unsupported legacy primary can coexist with supported secondary accounts.
        var supportedAccounts = accounts.Where(account => IsSupportedAccount(creatorSlug, account)).ToArray();
        if (supportedAccounts.Length == 0)
        {
            return (null, []);
        }

        // Why: Unattributed legacy rows belong to the primary and must stay untouched when it is unsupported.
        if (supportedAccounts.Contains(primary))
        {
            await _deckCacheStore.ClaimLegacyRowsAsync(creatorSlug, primary.Platform, primary.Username, cancellationToken).ConfigureAwait(false);
        }

        return (source, supportedAccounts);
    }

    private bool IsSupportedAccount(string creatorSlug, CreatorProfileAccount account)
    {
        if (account.Platform is CreatorPlatforms.Archidekt or CreatorPlatforms.Moxfield)
        {
            return true;
        }

        _logger.LogWarning("Creator {CreatorSlug} has unsupported platform {Platform}; skipping account {AccountUsername}.", creatorSlug, account.Platform, account.Username);
        return false;
    }

    private static HashSet<string> GetOwnedDeckIds(IReadOnlyList<CreatorDeckMembership> memberships, CreatorProfileAccount account)
        => memberships
            .Where(membership => membership.Platform == account.Platform && CreatorAccountNames.Equals(membership.AccountUsername, account.Username))
            .Select(membership => membership.DeckId)
            .ToHashSet(StringComparer.Ordinal);

    private static void AppendUniqueSamples(
        IReadOnlyList<CreatorDeckSample> accountSamples,
        string platform,
        HashSet<(string Platform, string DeckId)> sampledDecks,
        List<CreatorDeckSample> samples)
    {
        // Why: Co-authors share one sample, while distinct platforms may use the same raw id.
        foreach (var sample in accountSamples)
        {
            if (sampledDecks.Add((platform, sample.DeckId)))
            {
                samples.Add(sample);
            }
        }
    }

    private sealed record AccountCrawlContext(
        CreatorProfileSource Source,
        CreatorProfileAccount Account,
        IReadOnlyList<CreatorDeckCacheEntry> CacheEntries,
        HashSet<string> OwnedDeckIds,
        HashSet<string> RefusedDeckIds,
        bool ForceRefresh,
        CancellationToken CancellationToken);

    private sealed record AccountCrawlResult(
        IReadOnlyList<CreatorDeckSample> Samples,
        bool ListingCompleted,
        bool HasUncachedSample);

    private async Task<AccountCrawlResult> CrawlArchidektAsync(AccountCrawlContext context)
    {
        var (source, account, cacheEntries, ownedDeckIds, refusedDeckIds, forceRefresh, cancellationToken) = context;
        var creatorSlug = source.Slug;
        var resolvedUsername = await _archidektOwnerClient.ResolveUsernameAsync(account.Username, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resolvedUsername))
        {
            var fallbackInput = account.ProfileUrl ?? account.Username;
            if (!ArchidektOwnerUrl.TryGetUsername(fallbackInput, out resolvedUsername))
            {
                return new AccountCrawlResult(Array.Empty<CreatorDeckSample>(), false, false);
            }
        }

        var listing = await _archidektOwnerClient.ListDeckSummariesAsync(resolvedUsername, cancellationToken).ConfigureAwait(false);
        if (listing.HasUpstreamFailure)
        {
            _logger.LogWarning("Archidekt enumeration failed for {CreatorSlug}; leaving freshness stamp untouched.", creatorSlug);
            return new AccountCrawlResult(RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source), false, false);
        }

        var deckIdsToAttribute = new List<string>();
        var cacheByDeckId = cacheEntries.ToDictionary(entry => entry.DeckId, StringComparer.Ordinal);
        var samples = new List<CreatorDeckSample>();
        var hasUncachedSample = false;

        foreach (var summary in listing.Decks)
        {
            if (summary.Size > StapleStripper.MaxDeckSize)
            {
                continue;
            }

            if (!forceRefresh
                && cacheByDeckId.TryGetValue(summary.Id, out var cachedEntry)
                && !string.IsNullOrWhiteSpace(cachedEntry.ContentHash))
            {
                var sample = RebuildSampleFromCache(cachedEntry, source);
                if (sample.CardCount <= StapleStripper.MaxDeckSize)
                {
                    AddCachedSample(sample, deckIdsToAttribute, ownedDeckIds, samples);
                }

                continue;
            }

            var importedEntries = await _archidektDeckImporter.ImportAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            // Why: StapleStripper.FilterOversized sums every board downstream, so cache only the main deck.
            var entries = CreatorMainDeck.GetEntries(importedEntries);
            var size = entries.Sum(entry => entry.Quantity);
            if (size > StapleStripper.MaxDeckSize)
            {
                // Why: warm reads return every cache row, so oversized decks must never be cached.
                _logger.LogDebug("Skipping oversized Archidekt deck {DeckId} for {CreatorSlug} with {CardCount} cards.", summary.Id, creatorSlug, size);
                continue;
            }

            var contentHash = ComputeCanonicalHash(entries);
            cacheByDeckId.TryGetValue(summary.Id, out var cachedEntryForHashCompare);
            if (cachedEntryForHashCompare is not null && string.Equals(cachedEntryForHashCompare.ContentHash, contentHash, StringComparison.Ordinal))
            {
                // Why: The import confirms the content; attribution preserves the original cache timestamp.
                AddCachedSample(RebuildSampleFromCache(cachedEntryForHashCompare, source), deckIdsToAttribute, ownedDeckIds, samples);
                continue;
            }

            var cacheEntry = new CreatorDeckCacheEntry
            {
                CreatorSlug = creatorSlug,
                DeckId = summary.Id,
                Platform = account.Platform,
                ContentHash = contentHash,
                FolderId = summary.ParentFolderId,
                FolderName = summary.ParentFolderName,
                Size = size,
                ConfidenceMarker = ConfidenceMarker,
                Entries = entries,
                CachedUtc = _nowUtc()
            };

            if (!await TryCacheImportedDeckAsync(cacheEntry, account, refusedDeckIds, cancellationToken).ConfigureAwait(false))
            {
                hasUncachedSample = true;
            }
            samples.Add(RebuildSampleFromCache(cacheEntry, source));
        }

        await FlushAttributionsAsync(source, account, deckIdsToAttribute, cancellationToken).ConfigureAwait(false);
        return new AccountCrawlResult(samples, true, hasUncachedSample);
    }

    private async Task<AccountCrawlResult> CrawlMoxfieldAsync(AccountCrawlContext context)
    {
        var (source, account, cacheEntries, ownedDeckIds, refusedDeckIds, forceRefresh, cancellationToken) = context;
        var creatorSlug = source.Slug;
        var listing = await _moxfieldOwnerClient.ListDeckSummariesAsync(account.Username, cancellationToken).ConfigureAwait(false);
        if (listing.HasUpstreamFailure)
        {
            _logger.LogWarning("Moxfield enumeration failed for {CreatorSlug}; leaving freshness stamp untouched.", creatorSlug);
            return new AccountCrawlResult(RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source), false, false);
        }

        var deckIdsToAttribute = new List<string>();
        var cacheByDeckId = cacheEntries.ToDictionary(entry => entry.DeckId, StringComparer.Ordinal);
        var samples = new List<CreatorDeckSample>();
        var hasUncachedSample = false;
        foreach (var summary in listing.Decks)
        {
            // Why: Mirror the Archidekt size check to avoid a paced request and let a complete listing prune stale rows.
            if (summary.MainboardCount > StapleStripper.MaxDeckSize)
            {
                _logger.LogDebug("Skipping oversized Moxfield deck {DeckId} for {CreatorSlug} with listing count {MainboardCount}.", summary.PublicId, creatorSlug, summary.MainboardCount);
                continue;
            }

            if (!forceRefresh && cacheByDeckId.TryGetValue(summary.PublicId, out var cachedEntry) && !string.IsNullOrWhiteSpace(cachedEntry.ContentHash))
            {
                var sample = RebuildSampleFromCache(cachedEntry, source);
                if (sample.CardCount <= StapleStripper.MaxDeckSize)
                {
                    AddCachedSample(sample, deckIdsToAttribute, ownedDeckIds, samples);
                }

                continue;
            }

            using var importTimeout = new CancellationTokenSource(_moxfieldImportTimeout);
            using var importCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, importTimeout.Token);
            MoxfieldImportResult imported;
            try
            {
                imported = await _moxfieldPacer.RunAsync(
                    ct => _moxfieldDeckImporter.ImportWithSourceAsync(summary.PublicId, ct), importCancellation.Token).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && importTimeout.IsCancellationRequested)
            {
                _logger.LogWarning("Moxfield deck {DeckId} import timed out for {CreatorSlug}; stopping crawl and leaving freshness stamp untouched.", summary.PublicId, creatorSlug);
                await FlushAttributionsAsync(source, account, deckIdsToAttribute, cancellationToken).ConfigureAwait(false);
                var fallback = await ServeListedCacheAsync(source, account, ownedDeckIds, listing, cancellationToken).ConfigureAwait(false);
                return new AccountCrawlResult(fallback, false, hasUncachedSample);
            }
            if (imported.Source == MoxfieldImportSource.CommanderSpellbookFallback)
            {
                _logger.LogWarning("Moxfield deck {DeckId} for {CreatorSlug} came from the Spellbook fallback; stopping crawl and leaving freshness stamp untouched.", summary.PublicId, creatorSlug);
                await FlushAttributionsAsync(source, account, deckIdsToAttribute, cancellationToken).ConfigureAwait(false);
                var fallback = await ServeListedCacheAsync(source, account, ownedDeckIds, listing, cancellationToken).ConfigureAwait(false);
                return new AccountCrawlResult(fallback, false, hasUncachedSample);
            }

            // Why: StapleStripper.FilterOversized sums every board downstream, so the stored set must already be the main deck (l8z D-01).
            var entries = CreatorMainDeck.GetEntries(imported.Entries);
            var size = entries.Sum(entry => entry.Quantity);
            if (size > StapleStripper.MaxDeckSize)
            {
                // Why: warm reads return every cache row, so oversized decks must never be cached.
                _logger.LogDebug("Skipping oversized Moxfield deck {DeckId} for {CreatorSlug} with {CardCount} cards.", summary.PublicId, creatorSlug, size);
                continue;
            }

            var contentHash = ComputeCanonicalHash(entries);
            cacheByDeckId.TryGetValue(summary.PublicId, out var cachedEntryForHashCompare);
            if (cachedEntryForHashCompare is not null && string.Equals(cachedEntryForHashCompare.ContentHash, contentHash, StringComparison.Ordinal))
            {
                // Why: The import confirms the content; attribution preserves the original cache timestamp.
                AddCachedSample(RebuildSampleFromCache(cachedEntryForHashCompare, source), deckIdsToAttribute, ownedDeckIds, samples);
                continue;
            }

            var cacheEntry = new CreatorDeckCacheEntry
            {
                CreatorSlug = creatorSlug,
                DeckId = summary.PublicId,
                Platform = account.Platform,
                ContentHash = contentHash,
                FolderId = null,
                FolderName = null,
                Size = size,
                ConfidenceMarker = ConfidenceMarker,
                Entries = entries,
                CachedUtc = _nowUtc()
            };
            if (await TryCacheImportedDeckAsync(cacheEntry, account, refusedDeckIds, cancellationToken).ConfigureAwait(false))
            {
                ownedDeckIds.Add(cacheEntry.DeckId);
            }
            else
            {
                hasUncachedSample = true;
            }
            samples.Add(RebuildSampleFromCache(cacheEntry, source));
        }

        await FlushAttributionsAsync(source, account, deckIdsToAttribute, cancellationToken).ConfigureAwait(false);
        if (listing.IsTruncated)
        {
            _logger.LogWarning("Moxfield listing for {CreatorSlug} was truncated; preserving cache rows not returned by the listing.", creatorSlug);
        }
        else
        {
            // Why: A complete listing can retire this account's memberships while co-authors retain theirs.
            await _deckCacheStore.PruneAccountAsync(
                creatorSlug, account.Platform, account.Username, samples.Select(sample => sample.DeckId).ToArray(), cancellationToken).ConfigureAwait(false);
        }
        return new AccountCrawlResult(samples, true, hasUncachedSample);
    }

    private static void AddCachedSample(
        CreatorDeckSample sample, List<string> deckIdsToAttribute, HashSet<string> ownedDeckIds, List<CreatorDeckSample> samples)
    {
        // Why: Cache content can be shared across accounts, but each listing needs its own membership.
        deckIdsToAttribute.Add(sample.DeckId);
        ownedDeckIds.Add(sample.DeckId);
        samples.Add(sample);
    }

    private async Task FlushAttributionsAsync(
        CreatorProfileSource source, CreatorProfileAccount account, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken)
    {
        // Why: Persist accepted memberships before serving fallback rows or pruning a complete listing.
        if (deckIds.Count > 0)
        {
            await _deckCacheStore.AttributeAsync(source.Slug, account.Platform, account.Username, deckIds, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> TryCacheImportedDeckAsync(
        CreatorDeckCacheEntry entry, CreatorProfileAccount account, HashSet<string> refusedDeckIds, CancellationToken cancellationToken = default)
    {
        var cached = await _deckCacheStore.UpsertForAccountAsync(entry, account.Username, cancellationToken).ConfigureAwait(false);
        if (!cached && refusedDeckIds.Add(entry.DeckId))
        {
            _logger.LogWarning(
                "Could not cache deck {DeckId} for creator {CreatorSlug} on {Platform} and account {AccountUsername}; the raw deck id is in use on another platform or the account was removed.",
                entry.DeckId, entry.CreatorSlug, account.Platform, account.Username);
        }

        return cached;
    }

    private async Task<IReadOnlyList<CreatorDeckSample>> ServeListedCacheAsync(
        CreatorProfileSource source,
        CreatorProfileAccount account,
        HashSet<string> ownedDeckIds,
        MoxfieldDeckListResult listing,
        CancellationToken cancellationToken = default)
    {
        var currentCacheEntries = await _deckCacheStore.GetByCreatorAsync(source.Slug, cancellationToken).ConfigureAwait(false);
        // Why: A failed import can serve only this account's owned rows, including memberships accepted before it stopped.
        return RebuildOwnedSamples(FilterCacheForListing(currentCacheEntries, listing), account, ownedDeckIds, source);
    }

    private static IReadOnlyList<CreatorDeckCacheEntry> FilterCacheForListing(
        IReadOnlyList<CreatorDeckCacheEntry> cacheEntries,
        MoxfieldDeckListResult listing)
    {
        // Why: timeout and Spellbook-fallback returns never prune, so a pre-skipped deck's stale row would otherwise be served.
        var preSkippedIds = listing.Decks
            .Where(summary => summary.MainboardCount > StapleStripper.MaxDeckSize)
            .Select(summary => summary.PublicId)
            .ToHashSet(StringComparer.Ordinal);
        if (listing.IsTruncated)
        {
            return cacheEntries.Where(entry => !preSkippedIds.Contains(entry.DeckId)).ToArray();
        }

        var publicIds = listing.Decks.Select(summary => summary.PublicId).ToHashSet(StringComparer.Ordinal);
        return cacheEntries.Where(entry => publicIds.Contains(entry.DeckId) && !preSkippedIds.Contains(entry.DeckId)).ToArray();
    }

    private static IReadOnlyList<CreatorDeckSample> RebuildOwnedSamples(
        IEnumerable<CreatorDeckCacheEntry> cacheEntries, CreatorProfileAccount account, HashSet<string> ownedDeckIds, CreatorProfileSource source)
    {
        return cacheEntries
            .Where(entry => entry.Platform == account.Platform && ownedDeckIds.Contains(entry.DeckId))
            .Select(entry => RebuildSampleFromCache(entry, source))
            .ToArray();
    }

    private static CreatorDeckSample RebuildSampleFromCache(CreatorDeckCacheEntry entry, CreatorProfileSource source)
    {
        // Why: legacy rows cached before stripping at crawl contain all boards, and production has no force-refresh path.
        var entries = CreatorMainDeck.GetEntries(entry.Entries);
        return new CreatorDeckSample
        {
            DeckId = entry.DeckId,
            Entries = entries,
            CardCount = entries.Sum(deckEntry => deckEntry.Quantity),
            FolderId = entry.FolderId,
            FolderName = entry.FolderName,
            FolderWeight = ResolveFolderWeight(source, entry.FolderId),
            ConfidenceMarker = entry.ConfidenceMarker
        };
    }

    private static double ResolveFolderWeight(CreatorProfileSource source, int? folderId)
    {
        if (folderId is not null && source.FolderWeights.TryGetValue(folderId.Value, out var configuredWeight))
        {
            return configuredWeight;
        }

        return 1.0;
    }

    private static string ComputeCanonicalHash(IEnumerable<DeckEntry> entries)
    {
        var canonical = entries
            .OrderBy(entry => entry.NormalizedName, StringComparer.Ordinal)
            .ThenBy(entry => entry.Board, StringComparer.Ordinal)
            .ThenBy(entry => entry.Category, StringComparer.Ordinal)
            .ThenBy(entry => entry.SetCode, StringComparer.Ordinal)
            .ThenBy(entry => entry.CollectorNumber, StringComparer.Ordinal)
            .Select(entry => string.Join(
                "|",
                entry.NormalizedName ?? string.Empty,
                entry.Quantity,
                entry.Board ?? string.Empty,
                entry.Category ?? string.Empty,
                entry.SetCode ?? string.Empty,
                entry.CollectorNumber ?? string.Empty,
                entry.IsFoil));
        var payload = string.Join("\n", canonical);
        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }
}
