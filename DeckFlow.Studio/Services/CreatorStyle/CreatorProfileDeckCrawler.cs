using DeckFlow.Web.Services;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    // The shared cache persists this prefix with the hash and serializes the full entry payload.
    private const string CacheFormatPrefix = "v2:";

    private readonly ICreatorDeckCacheStore _deckCacheStore;
    private readonly ICreatorDeckCurationStore _curationStore;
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
        ICreatorDeckCurationStore curationStore,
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
        ArgumentNullException.ThrowIfNull(curationStore);
        _archidektOwnerClient = archidektOwnerClient;
        _archidektDeckImporter = archidektDeckImporter;
        _moxfieldOwnerClient = moxfieldOwnerClient;
        _moxfieldDeckImporter = moxfieldDeckImporter;
        _moxfieldPacer = moxfieldPacer;
        _profileSourceStore = profileSourceStore;
        _deckCacheStore = deckCacheStore;
        _curationStore = curationStore;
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
        var importedDecks = new HashSet<(string Platform, string DeckId)>();
        var manualDecks = await _curationStore.GetManualDecksAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
        HashSet<(string Platform, string DeckId)> manualDeckKeys = manualDecks.Select(deck => (deck.Platform, deck.DeckId)).ToHashSet();
        var refusedDeckIds = new HashSet<string>(StringComparer.Ordinal);
        var stampedAnyAccount = false;
        foreach (var account in accounts)
        {
            var ownedDeckIds = GetOwnedDeckIds(memberships, account);
            // Why: A preceding account can add a reusable row or prune its last membership.
            var cacheEntries = await _deckCacheStore.GetByCreatorAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
            var isFresh = account.LastCrawledUtc is { } stamp && (_nowUtc() - stamp) < _freshnessWindow;

            IReadOnlyList<CreatorDeckSample> accountSamples;
            // Why: Upgrade legacy rows on their owning account even when its crawl stamp is fresh.
            if (!forceRefresh && isFresh && !cacheEntries.Any(entry =>
                    entry.Platform == account.Platform && ownedDeckIds.Contains(entry.DeckId) && !IsCurrentCacheFormat(entry)))
            {
                _logger.LogDebug("Serving creator {CreatorSlug} account {AccountUsername} from warm cache.", StudioRequestGuard.SanitizeForLog(creatorSlug), StudioRequestGuard.SanitizeForLog(account.Username));
                accountSamples = RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source);
            }
            else
            {
                var platformRows = cacheEntries.Where(entry => entry.Platform == account.Platform).ToArray();
                var context = new AccountCrawlContext(source, account, platformRows, ownedDeckIds, refusedDeckIds,
                    importedDecks, manualDeckKeys, forceRefresh, cancellationToken);
                var crawl = await CrawlAccountAsync(context).ConfigureAwait(false);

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

        if (forceRefresh)
        {
            foreach (var deck in manualDecks)
            {
                // Why: An account import already fetched this exact platform deck during this crawl.
                if (!importedDecks.Contains((deck.Platform, deck.DeckId)))
                {
                    await RefreshManualDeckAsync(source.Slug, deck, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        await AppendManualSamplesAsync(source, sampledDecks, samples, cacheEntries: null, cancellationToken).ConfigureAwait(false);
        return samples;
    }

    /// <summary>Serves the builder's cached account and manual decks.</summary>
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

        await AppendManualSamplesAsync(source, sampledDecks, samples, cacheEntries, cancellationToken).ConfigureAwait(false);
        return samples;
    }

    /// <summary>Imports a supported deck URL and adds it to the builder's manual decks.</summary>
    /// <param name="slug">Creator slug.</param>
    /// <param name="deckUrl">An Archidekt or Moxfield deck URL.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The added deck identifier or an owner-facing error.</returns>
    public async Task<ManualDeckImportResult> ImportManualDeckAsync(string slug, string deckUrl, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(deckUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return new("Enter an Archidekt or Moxfield deck URL.", null);
        }

        string platform;
        string deckId;
        if (DeckSourceHost.IsArchidekt(uri) && ArchidektApiUrl.TryGetDeckId(deckUrl, out deckId))
        {
            platform = CreatorPlatforms.Archidekt;
        }
        else if (DeckSourceHost.IsMoxfield(uri) && MoxfieldApiUrl.TryGetDeckId(deckUrl, out deckId))
        {
            platform = CreatorPlatforms.Moxfield;
        }
        else
        {
            return new("Enter a valid Archidekt or Moxfield deck URL.", null);
        }

        (CreatorProfileSource? source, IReadOnlyList<CreatorProfileAccount> _) =
            await PrepareAccountsAsync(slug, ct).ConfigureAwait(false);
        if (source is null)
        {
            return new("This builder has no supported profile source.", null);
        }

        (CreatorDeckCacheEntry? entry, string? error) = await ImportSingleDeckAsync(slug, platform, deckId, ct).ConfigureAwait(false);
        if (entry is null)
        {
            return new(error, null);
        }

        if (entry.Size > StapleStripper.MaxDeckSize)
        {
            return new($"This deck has {entry.Size} cards. The maximum is {StapleStripper.MaxDeckSize}.", null);
        }

        if (!await _curationStore.AddManualDeckAsync(slug, entry, deckUrl, ct).ConfigureAwait(false))
        {
            return new("This deck could not be added because its ID is already in use.", null);
        }

        return new(null, deckId);
    }

    private async Task RefreshManualDeckAsync(string slug, CreatorManualDeck deck, CancellationToken cancellationToken)
    {
        (CreatorDeckCacheEntry? entry, string? error) = await ImportSingleDeckAsync(
            slug, deck.Platform, deck.DeckId, cancellationToken).ConfigureAwait(false);
        if (entry is null)
        {
            _logger.LogWarning("Could not refresh manual deck {DeckId} for {CreatorSlug}: {Error}", deck.DeckId, StudioRequestGuard.SanitizeForLog(slug), error);
            return;
        }

        if (entry.Size > StapleStripper.MaxDeckSize)
        {
            var skip = OversizedDeck(deck.Platform, string.Empty, deck.DeckId, entry.DeckName, entry.Size);
            await _curationStore.ReplaceSkippedForAccountAsync(
                slug, deck.Platform, string.Empty, [skip], merge: true, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Why: The guarded update leaves a deck removed during the import removed.
        await _curationStore.RefreshManualDeckAsync(slug, entry, cancellationToken).ConfigureAwait(false);
    }

    private async Task AppendManualSamplesAsync(
        CreatorProfileSource source,
        HashSet<(string Platform, string DeckId)> sampledDecks,
        List<CreatorDeckSample> samples,
        IReadOnlyList<CreatorDeckCacheEntry>? cacheEntries,
        CancellationToken cancellationToken)
    {
        var manualDecks = await _curationStore.GetManualDecksAsync(source.Slug, cancellationToken).ConfigureAwait(false);
        if (manualDecks.Count == 0)
        {
            return;
        }

        cacheEntries ??= await _deckCacheStore.GetByCreatorAsync(source.Slug, cancellationToken).ConfigureAwait(false);
        var cacheByDeckId = cacheEntries.ToDictionary(entry => entry.DeckId, StringComparer.Ordinal);
        foreach (var deck in manualDecks)
        {
            if (cacheByDeckId.TryGetValue(deck.DeckId, out var entry) && entry.Platform == deck.Platform)
            {
                AppendUniqueSamples([RebuildSampleFromCache(entry, source)], deck.Platform, sampledDecks, samples);
            }
        }
    }

    private async Task<(CreatorDeckCacheEntry? Entry, string? Error)> ImportSingleDeckAsync(
        string slug, string platform, string deckId, CancellationToken cancellationToken)
    {
        try
        {
            switch (platform)
            {
                case CreatorPlatforms.Archidekt:
                    var archidekt = await _archidektDeckImporter.ImportWithNameAsync(deckId, cancellationToken).ConfigureAwait(false);
                    return (CreateCacheEntry(slug, platform, deckId, archidekt.Entries, archidekt.DeckName), null);
                case CreatorPlatforms.Moxfield:
                    var moxfield = await ImportMoxfieldAsync(deckId, cancellationToken).ConfigureAwait(false);
                    if (moxfield is null)
                    {
                        return (null, "Moxfield took too long to respond. Try importing again.");
                    }

                    if (moxfield.Source == MoxfieldImportSource.CommanderSpellbookFallback)
                    {
                        return (null, "Moxfield returned a fallback deck. Try importing again later.");
                    }

                    return (CreateCacheEntry(slug, platform, deckId, moxfield.Entries, moxfield.DeckName), null);
                default:
                    return (null, "This deck platform is unsupported.");
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not import {Platform} deck {DeckId} for {CreatorSlug}.", platform, deckId, StudioRequestGuard.SanitizeForLog(slug));
            return (null, "The deck could not be imported. Check the URL and try again.");
        }
    }

    private async Task<MoxfieldImportResult?> ImportMoxfieldAsync(string deckId, CancellationToken cancellationToken)
    {
        using var importTimeout = new CancellationTokenSource(_moxfieldImportTimeout);
        using var importCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, importTimeout.Token);
        try
        {
            return await _moxfieldPacer.RunAsync(
                ct => _moxfieldDeckImporter.ImportWithSourceAsync(deckId, ct), importCancellation.Token).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested && importTimeout.IsCancellationRequested)
        {
            return null;
        }
    }

    private CreatorDeckCacheEntry CreateCacheEntry(
        string slug, string platform, string deckId, IReadOnlyList<DeckEntry> importedEntries, string? name,
        int? folderId = null, string? folderName = null)
    {
        // Why: The size limit and canonical hash both apply to the main deck.
        var entries = CreatorMainDeck.GetEntries(importedEntries);
        return new CreatorDeckCacheEntry
        {
            CreatorSlug = slug,
            DeckId = deckId,
            Platform = platform,
            DeckName = name,
            ContentHash = ComputeCanonicalHash(entries),
            FolderId = folderId,
            FolderName = folderName,
            Size = entries.Sum(entry => entry.Quantity),
            ConfidenceMarker = ConfidenceMarker,
            Entries = entries,
            CachedUtc = _nowUtc()
        };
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

        _logger.LogWarning("Creator {CreatorSlug} has unsupported platform {Platform}; skipping account {AccountUsername}.", StudioRequestGuard.SanitizeForLog(creatorSlug), account.Platform, StudioRequestGuard.SanitizeForLog(account.Username));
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
        HashSet<(string Platform, string DeckId)> ImportedDecks,
        HashSet<(string Platform, string DeckId)> ManualDecks,
        bool ForceRefresh,
        CancellationToken CancellationToken)
    {
        public List<CreatorSkippedDeck> Skipped { get; init; } = [];
        public List<(string DeckId, string? Name)> ReusedDecks { get; init; } = [];
    }

    private sealed record AccountCrawlResult(
        IReadOnlyList<CreatorDeckSample> Samples,
        bool ListingCompleted,
        bool HasUncachedSample,
        bool ListingTruncated = false);

    private async Task<AccountCrawlResult> CrawlAccountAsync(AccountCrawlContext context)
    {
        var account = context.Account;
        AccountCrawlResult result;
        try
        {
            result = account.Platform switch
            {
                CreatorPlatforms.Moxfield => await CrawlMoxfieldAsync(context).ConfigureAwait(false),
                CreatorPlatforms.Archidekt => await CrawlArchidektAsync(context).ConfigureAwait(false),
                _ => throw new InvalidOperationException($"Unsupported creator platform '{account.Platform}'.")
            };
        }
        catch (Exception) when (!context.CancellationToken.IsCancellationRequested && context.Skipped.Count > 0)
        {
            await SaveAccountSkipsAsync(context, merge: true).ConfigureAwait(false);
            throw;
        }

        if (result.ListingCompleted || context.Skipped.Count > 0)
        {
            // Why: Partial listings only establish facts about decks seen before truncation or failure.
            await SaveAccountSkipsAsync(context, merge: !result.ListingCompleted || result.ListingTruncated).ConfigureAwait(false);
        }

        return result;
    }

    private Task<bool> SaveAccountSkipsAsync(AccountCrawlContext context, bool merge)
        => _curationStore.ReplaceSkippedForAccountAsync(context.Source.Slug, context.Account.Platform,
            context.Account.Username, context.Skipped, merge, context.CancellationToken);

    private CreatorSkippedDeck OversizedDeck(string platform, string username, string deckId, string? name, int size)
        => new()
        {
            Platform = platform,
            AccountUsername = username,
            DeckId = deckId,
            DeckName = name,
            CardCount = size,
            Reason = "oversized",
            SeenUtc = _nowUtc()
        };

    private async Task<AccountCrawlResult> CrawlArchidektAsync(AccountCrawlContext context)
    {
        var (source, account, cacheEntries, _, refusedDeckIds, importedDecks, manualDecks, forceRefresh, cancellationToken) = context;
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
        // Why: Failed pagination still returns summaries collected from earlier pages.
        foreach (var summary in listing.Decks)
        {
            if (summary.Size > StapleStripper.MaxDeckSize)
            {
                context.Skipped.Add(OversizedDeck(account.Platform, account.Username, summary.Id, summary.Name, summary.Size));
            }
        }

        if (listing.HasUpstreamFailure)
        {
            _logger.LogWarning("Archidekt enumeration failed for {CreatorSlug}; leaving freshness stamp untouched.", StudioRequestGuard.SanitizeForLog(creatorSlug));
            return new AccountCrawlResult(RebuildOwnedSamples(cacheEntries, account, context.OwnedDeckIds, source), false, false);
        }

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
                && IsCurrentCacheFormat(cachedEntry))
            {
                var sample = RebuildSampleFromCache(cachedEntry, source);
                if (sample.CardCount <= StapleStripper.MaxDeckSize)
                {
                    AddValidCachedSample(context, sample, summary.Name, samples);
                }

                continue;
            }

            importedDecks.Add((account.Platform, summary.Id));
            var imported = await _archidektDeckImporter.ImportWithNameAsync(summary.Id, cancellationToken).ConfigureAwait(false);
            cacheByDeckId.TryGetValue(summary.Id, out var existing);
            var manual = manualDecks.Contains((account.Platform, summary.Id));
            // Why: A refresh through the account listing must also preserve existing manual-deck folders.
            var cacheEntry = CreateCacheEntry(creatorSlug, account.Platform, summary.Id, imported.Entries,
                imported.DeckName ?? summary.Name, (manual ? existing?.FolderId : null) ?? summary.ParentFolderId,
                (manual ? existing?.FolderName : null) ?? summary.ParentFolderName);
            if (cacheEntry.Size > StapleStripper.MaxDeckSize)
            {
                context.Skipped.Add(OversizedDeck(account.Platform, account.Username, summary.Id, cacheEntry.DeckName, cacheEntry.Size));
                _logger.LogDebug("Skipping oversized Archidekt deck {DeckId} for {CreatorSlug} with {CardCount} cards.", summary.Id, StudioRequestGuard.SanitizeForLog(creatorSlug), cacheEntry.Size);
                continue;
            }

            if (existing is not null && string.Equals(existing.ContentHash, cacheEntry.ContentHash, StringComparison.Ordinal))
            {
                AddValidCachedSample(context, RebuildSampleFromCache(existing, source), cacheEntry.DeckName, samples);
                continue;
            }

            if (!await TryCacheImportedDeckAsync(cacheEntry, account, refusedDeckIds, cancellationToken).ConfigureAwait(false))
            {
                hasUncachedSample = true;
            }
            samples.Add(RebuildSampleFromCache(cacheEntry, source));
        }

        await FlushAttributionsAsync(context).ConfigureAwait(false);
        var crawledDeckIds = samples.Select(sample => sample.DeckId).ToHashSet(StringComparer.Ordinal);
        var staleLegacyIds = cacheEntries
            .Where(entry => context.OwnedDeckIds.Contains(entry.DeckId)
                && !IsCurrentCacheFormat(entry) && !crawledDeckIds.Contains(entry.DeckId))
            .Select(entry => entry.DeckId)
            .ToHashSet(StringComparer.Ordinal);
        if (staleLegacyIds.Count > 0)
        {
            // Why: Archidekt caps its listing. Keep current rows and remove only this account's memberships
            // for legacy rows it could not upgrade, so co-authors and manual decks retain their cache.
            var memberships = await _deckCacheStore.GetMembershipsAsync(creatorSlug, cancellationToken).ConfigureAwait(false);
            var keepDeckIds = GetOwnedDeckIds(memberships, account);
            keepDeckIds.ExceptWith(staleLegacyIds);
            await _deckCacheStore.PruneAccountAsync(creatorSlug, account.Platform, account.Username, keepDeckIds, cancellationToken)
                .ConfigureAwait(false);
        }

        return new AccountCrawlResult(samples, true, hasUncachedSample);
    }

    private async Task<AccountCrawlResult> CrawlMoxfieldAsync(AccountCrawlContext context)
    {
        var (source, account, cacheEntries, ownedDeckIds, refusedDeckIds, importedDecks, manualDecks, forceRefresh, cancellationToken) = context;
        var creatorSlug = source.Slug;
        var listing = await _moxfieldOwnerClient.ListDeckSummariesAsync(account.Username, cancellationToken).ConfigureAwait(false);
        // Why: The listing can establish an oversized deck even if another deck's import fails.
        foreach (var summary in listing.Decks)
        {
            if (summary.MainboardCount is int listingSize && listingSize > StapleStripper.MaxDeckSize)
            {
                context.Skipped.Add(OversizedDeck(account.Platform, account.Username, summary.PublicId, summary.Name, listingSize));
            }
        }

        if (listing.HasUpstreamFailure)
        {
            _logger.LogWarning("Moxfield enumeration failed for {CreatorSlug}; leaving freshness stamp untouched.", StudioRequestGuard.SanitizeForLog(creatorSlug));
            return new AccountCrawlResult(RebuildOwnedSamples(cacheEntries, account, ownedDeckIds, source), false, false);
        }

        var cacheByDeckId = cacheEntries.ToDictionary(entry => entry.DeckId, StringComparer.Ordinal);
        var samples = new List<CreatorDeckSample>();
        var hasUncachedSample = false;
        foreach (var summary in listing.Decks)
        {
            // Why: Mirror the Archidekt size check to avoid a paced request and let a complete listing prune stale rows.
            if (summary.MainboardCount > StapleStripper.MaxDeckSize)
            {
                _logger.LogDebug("Skipping oversized Moxfield deck {DeckId} for {CreatorSlug} with listing count {MainboardCount}.", summary.PublicId, StudioRequestGuard.SanitizeForLog(creatorSlug), summary.MainboardCount);
                continue;
            }

            if (!forceRefresh && cacheByDeckId.TryGetValue(summary.PublicId, out var cachedEntry) && IsCurrentCacheFormat(cachedEntry))
            {
                var sample = RebuildSampleFromCache(cachedEntry, source);
                if (sample.CardCount <= StapleStripper.MaxDeckSize)
                {
                    AddValidCachedSample(context, sample, summary.Name, samples);
                }

                continue;
            }

            importedDecks.Add((account.Platform, summary.PublicId));
            var imported = await ImportMoxfieldAsync(summary.PublicId, cancellationToken).ConfigureAwait(false);
            if (imported is null)
            {
                _logger.LogWarning("Moxfield deck {DeckId} import timed out for {CreatorSlug}; stopping crawl and leaving freshness stamp untouched.", summary.PublicId, StudioRequestGuard.SanitizeForLog(creatorSlug));
                await FlushAttributionsAsync(context).ConfigureAwait(false);
                var fallback = await ServeListedCacheAsync(source, account, ownedDeckIds, listing, cancellationToken).ConfigureAwait(false);
                return new AccountCrawlResult(fallback, false, hasUncachedSample);
            }
            if (imported.Source == MoxfieldImportSource.CommanderSpellbookFallback)
            {
                _logger.LogWarning("Moxfield deck {DeckId} for {CreatorSlug} came from the Spellbook fallback; stopping crawl and leaving freshness stamp untouched.", summary.PublicId, StudioRequestGuard.SanitizeForLog(creatorSlug));
                await FlushAttributionsAsync(context).ConfigureAwait(false);
                var fallback = await ServeListedCacheAsync(source, account, ownedDeckIds, listing, cancellationToken).ConfigureAwait(false);
                return new AccountCrawlResult(fallback, false, hasUncachedSample);
            }

            // Why: StapleStripper.FilterOversized sums every board downstream, so the stored set must already be the main deck (l8z D-01).
            cacheByDeckId.TryGetValue(summary.PublicId, out var existing);
            var manual = manualDecks.Contains((account.Platform, summary.PublicId));
            var cacheEntry = CreateCacheEntry(creatorSlug, account.Platform, summary.PublicId, imported.Entries,
                imported.DeckName ?? summary.Name, manual ? existing?.FolderId : null, manual ? existing?.FolderName : null);
            if (cacheEntry.Size > StapleStripper.MaxDeckSize)
            {
                context.Skipped.Add(OversizedDeck(account.Platform, account.Username, summary.PublicId, cacheEntry.DeckName, cacheEntry.Size));
                _logger.LogDebug("Skipping oversized Moxfield deck {DeckId} for {CreatorSlug} with {CardCount} cards.", summary.PublicId, StudioRequestGuard.SanitizeForLog(creatorSlug), cacheEntry.Size);
                continue;
            }

            if (existing is not null && string.Equals(existing.ContentHash, cacheEntry.ContentHash, StringComparison.Ordinal))
            {
                AddValidCachedSample(context, RebuildSampleFromCache(existing, source), cacheEntry.DeckName, samples);
                continue;
            }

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

        await FlushAttributionsAsync(context).ConfigureAwait(false);
        if (listing.IsTruncated)
        {
            _logger.LogWarning("Moxfield listing for {CreatorSlug} was truncated; preserving cache rows not returned by the listing.", StudioRequestGuard.SanitizeForLog(creatorSlug));
        }
        else
        {
            // Why: A complete listing can retire this account's memberships while co-authors retain theirs.
            await _deckCacheStore.PruneAccountAsync(
                creatorSlug, account.Platform, account.Username, samples.Select(sample => sample.DeckId).ToArray(), cancellationToken).ConfigureAwait(false);
        }
        return new AccountCrawlResult(samples, true, hasUncachedSample, listing.IsTruncated);
    }

    private static void AddValidCachedSample(
        AccountCrawlContext context, CreatorDeckSample sample, string? name, List<CreatorDeckSample> samples)
    {
        context.ReusedDecks.Add((sample.DeckId, name));
        context.OwnedDeckIds.Add(sample.DeckId);
        samples.Add(sample);
    }

    private async Task FlushAttributionsAsync(AccountCrawlContext context)
    {
        if (context.ReusedDecks.Count == 0)
        {
            return;
        }

        var account = context.Account;
        var slug = context.Source.Slug;
        var cancellationToken = context.CancellationToken;
        var deckIds = context.ReusedDecks.Select(deck => deck.DeckId).ToArray();
        // Why: A reused row needs a live membership before MarkValidAsync can clear a skip.
        await _deckCacheStore.AttributeAsync(slug, account.Platform, account.Username, deckIds, cancellationToken).ConfigureAwait(false);
        foreach ((string deckId, string? name) in context.ReusedDecks)
        {
            await _curationStore.MarkValidAsync(slug, account.Platform, deckId, name, cancellationToken).ConfigureAwait(false);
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
                entry.DeckId, StudioRequestGuard.SanitizeForLog(entry.CreatorSlug), account.Platform, StudioRequestGuard.SanitizeForLog(account.Username));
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
            Platform = entry.Platform,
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

    private static bool IsCurrentCacheFormat(CreatorDeckCacheEntry entry)
        => entry.ContentHash.StartsWith(CacheFormatPrefix, StringComparison.Ordinal);

    private static string ComputeCanonicalHash(IEnumerable<DeckEntry> entries)
    {
        var canonical = entries
            .Select(entry => JsonSerializer.Serialize(new
            {
                entry.NormalizedName,
                entry.Quantity,
                entry.Board,
                entry.Category,
                entry.SetCode,
                entry.CollectorNumber,
                entry.IsFoil,
                entry.CategoryLabels
            }))
            .OrderBy(row => row, StringComparer.Ordinal);
        var payload = string.Join("\n", canonical);
        var bytes = Encoding.UTF8.GetBytes(payload);
        var hash = SHA256.HashData(bytes);
        return CacheFormatPrefix + Convert.ToHexString(hash);
    }
}
