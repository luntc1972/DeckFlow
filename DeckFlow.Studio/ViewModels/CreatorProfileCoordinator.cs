using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Studio.Models;
using DeckFlow.Studio.Services.CreatorStyle;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.ViewModels;

/// <summary>Coordinates creator source persistence and measured profile generation.</summary>
public sealed class CreatorProfileCoordinator
{
    private const string SuppressedCreatorError = "This creator is suppressed and cannot be rebuilt.";

    private const int MaxRunAttempts = 4;

    private static readonly TimeSpan DefaultRunTimeout = TimeSpan.FromMinutes(10);
    private static readonly StringComparer PlatformComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly IReadOnlySet<string> AllowedPlatforms = CreatorPlatforms.Supported;

    private readonly ICreatorProfileSourceStore _sourceStore;
    private readonly ICreatorSuppressionGate _suppressionGate;
    private readonly ICreatorDeckCurationStore _curationStore;
    private readonly Func<string, string, CancellationToken, Task<ManualDeckImportResult>> _importManualDeckAsync;
    private readonly Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> _buildDetailedAsync;
    private readonly Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> _measureFromCacheAsync;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _runTimeout;
    private readonly ICreatorCardTagCache? _cardTagCache;
    private readonly ILogger<CreatorProfileCoordinator> _logger;

    /// <summary>
    /// Creates the creator-profile workflow coordinator.
    /// </summary>
    /// <param name="sourceStore">Store persisting the creator profile-source mapping.</param>
    /// <param name="builder">Builder that runs the crawl-plus-measure pipeline.</param>
    /// <param name="suppressionGate">Gate that determines whether a creator is suppressed.</param>
    /// <param name="curationStore">Store persisting owner deck selections and manual decks.</param>
    /// <param name="crawler">Crawler that imports individual manual decks.</param>
    /// <param name="timeProvider">Clock used to timestamp profile updates.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="cardTagCache">Optional cache used to detect progress after a timeout.</param>
    public CreatorProfileCoordinator(
        ICreatorProfileSourceStore sourceStore,
        MeasuredStyleProfileBuilder builder,
        ICreatorSuppressionGate suppressionGate,
        ICreatorDeckCurationStore curationStore,
        CreatorProfileDeckCrawler crawler,
        TimeProvider timeProvider,
        ILogger<CreatorProfileCoordinator>? logger = null,
        ICreatorCardTagCache? cardTagCache = null)
        : this(
            sourceStore,
            BindBuildDelegate(builder),
            timeProvider: timeProvider,
            logger: logger,
            runTimeout: null,
            suppressionGate: suppressionGate,
            measureFromCacheAsync: builder.BuildDetailedFromCacheAsync,
            curationStore: curationStore,
            importManualDeckAsync: crawler.ImportManualDeckAsync,
            cardTagCache: cardTagCache)
    {
    }

    /// <summary>
    /// Test seam constructor: substitutes the build delegate and the clock so facts can drive
    /// deterministic crawl outcomes without a real <see cref="MeasuredStyleProfileBuilder"/>.
    /// </summary>
    /// <param name="sourceStore">Store persisting the creator profile-source mapping.</param>
    /// <param name="buildDetailedAsync">Delegate standing in for <see cref="MeasuredStyleProfileBuilder.BuildDetailedAsync"/>.</param>
    /// <param name="timeProvider">Optional clock override; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="logger">Optional logger; defaults to a no-op logger.</param>
    /// <param name="runTimeout">
    /// Optional run-timeout override; defaults to the production ten-minute constant. Lets a fact
    /// supply a short deterministic interval instead of waiting out the real timeout.
    /// </param>
    /// <param name="suppressionGate">Gate that determines whether a creator is suppressed.</param>
    /// <param name="measureFromCacheAsync">Delegate that measures cached decks after a committed change.</param>
    /// <param name="curationStore">Store persisting owner deck selections and manual decks.</param>
    /// <param name="importManualDeckAsync">Delegate that imports a manual deck from its URL.</param>
    /// <param name="cardTagCache">Optional cache used to detect progress after a timeout.</param>
    internal CreatorProfileCoordinator(
        ICreatorProfileSourceStore sourceStore,
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> buildDetailedAsync,
        TimeProvider? timeProvider,
        ILogger<CreatorProfileCoordinator>? logger,
        TimeSpan? runTimeout,
        ICreatorSuppressionGate suppressionGate,
        Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> measureFromCacheAsync,
        ICreatorDeckCurationStore curationStore,
        Func<string, string, CancellationToken, Task<ManualDeckImportResult>> importManualDeckAsync,
        ICreatorCardTagCache? cardTagCache = null)
    {
        ArgumentNullException.ThrowIfNull(sourceStore);
        ArgumentNullException.ThrowIfNull(buildDetailedAsync);
        ArgumentNullException.ThrowIfNull(suppressionGate);
        ArgumentNullException.ThrowIfNull(measureFromCacheAsync);
        ArgumentNullException.ThrowIfNull(curationStore);
        ArgumentNullException.ThrowIfNull(importManualDeckAsync);
        _sourceStore = sourceStore;
        _suppressionGate = suppressionGate;
        _curationStore = curationStore;
        _importManualDeckAsync = importManualDeckAsync;
        _buildDetailedAsync = buildDetailedAsync;
        _measureFromCacheAsync = measureFromCacheAsync;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<CreatorProfileCoordinator>.Instance;
        _runTimeout = runTimeout ?? DefaultRunTimeout;
        _cardTagCache = cardTagCache;
    }

    /// <summary>Validates the input, updates the source and builds the measured report.</summary>
    /// <param name="input">Creator profile input.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The measured profile or an operator notice.</returns>
    public async Task<CreatorProfileViewModel> RunAsync(CreatorProfileInputModel input, CancellationToken cancellationToken = default)
    {
        var validationErrors = new Dictionary<string, IReadOnlyList<string>>();
        input ??= new CreatorProfileInputModel();

        var normalizedSlug = NormalizeKey(input.Slug);
        var normalizedPlatform = NormalizeKey(input.Platform);
        var trimmedUsername = input.Username?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalizedSlug))
        {
            validationErrors[nameof(CreatorProfileInputModel.Slug)] = ["Enter a creator slug."];
        }

        if (string.IsNullOrWhiteSpace(trimmedUsername))
        {
            validationErrors[nameof(CreatorProfileInputModel.Username)] = ["Enter a profile username."];
        }

        if (!AllowedPlatforms.Contains(normalizedPlatform))
        {
            validationErrors[nameof(CreatorProfileInputModel.Platform)] = ["Platform must be archidekt|moxfield."];
        }

        var normalizedInput = new CreatorProfileInputModel
        {
            Slug = normalizedSlug,
            Username = trimmedUsername,
            DisplayName = input.DisplayName,
            Platform = normalizedPlatform,
            ForceRefresh = input.ForceRefresh,
        };

        if (validationErrors.Count > 0)
        {
            return BuildViewModel(normalizedInput, validationErrors: validationErrors);
        }

        try
        {
            if (await _suppressionGate.IsSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
            {
                return BuildViewModel(
                    normalizedInput,
                    errorMessage: SuppressedCreatorError);
            }
        }
        catch (OperationCanceledException exception)
        {
            _logger.LogWarning(exception, "Creator suppression check was canceled for {CreatorSlug}.", normalizedSlug);
            return BuildViewModel(normalizedInput, errorMessage: "Creator suppression check was canceled.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Creator suppression check failed for {CreatorSlug}.", normalizedSlug);
            return BuildViewModel(normalizedInput, errorMessage: "Could not check creator suppression. Try again.");
        }

        try
        {
            MeasuredStyleBuildResult result = await BuildWithContinuationAsync(
                normalizedSlug,
                runToken => _buildDetailedAsync(normalizedSlug, normalizedPlatform, runToken),
                cancellationToken,
                PrepareSourceAsync).ConfigureAwait(false);
            DeckTendenciesReport report = DeckTendenciesReportBuilder.Build(result.Samples, result.CardCategories, result.Baseline);
            return BuildViewModel(normalizedInput, result.Profile, report);
        }
        catch (OperationCanceledException exception)
        {
            _logger.LogWarning(exception, "Creator profile run for {CreatorSlug} timed out or was canceled.", normalizedSlug);
            if (cancellationToken.IsCancellationRequested)
            {
                return BuildViewModel(normalizedInput, errorMessage: "Creator crawl and measurement was canceled.");
            }

            if (exception is CardTagProgressTimeoutException timeout)
            {
                return BuildViewModel(
                    normalizedInput,
                    errorMessage: $"Timed out after {timeout.Attempts} attempts while looking up card tags. "
                        + $"{timeout.TagsSaved} card tags were saved, so the next run continues from there — "
                        + "select Run Crawl + Measure again.");
            }

            return BuildViewModel(
                normalizedInput,
                errorMessage: "Creator crawl and measurement timed out. Try again in a moment.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to run creator profile pipeline for {CreatorSlug} on {Platform}.", normalizedSlug, normalizedPlatform);
            return BuildViewModel(
                normalizedInput,
                errorMessage: "Creator crawl and measurement failed. Check the logs and try again.");
        }

        async Task PrepareSourceAsync(CancellationToken runToken)
        {
            DateTimeOffset nowUtc = _timeProvider.GetUtcNow();

            CreatorProfileSource? existing = await _sourceStore.GetBySlugAsync(normalizedSlug, runToken).ConfigureAwait(false);
            // Why: Account identity follows SQLite NOCASE, so ASCII casing edits keep existing memberships.
            bool identityChanged = existing is not null
                && (!PlatformComparer.Equals(existing.Platform, normalizedPlatform)
                    || !CreatorAccountNames.Equals(existing.ProfileUsername, trimmedUsername));

            if (identityChanged)
            {
                // Why: Replacing the primary removes its old memberships and resets the new account's freshness.
                await _sourceStore.ReplacePrimaryAccountAsync(
                    normalizedSlug, normalizedPlatform, trimmedUsername, existing!.ProfileUrl, runToken).ConfigureAwait(false);
            }

            if (normalizedInput.ForceRefresh)
            {
                // Why: The crawler checks each account's stamp, including the lazily materialized primary.
                await _sourceStore.ClearAccountsLastCrawledAsync(normalizedSlug, runToken).ConfigureAwait(false);
            }

            var upsertedSource = new CreatorProfileSource
            {
                Slug = normalizedSlug,
                Platform = normalizedPlatform,
                ProfileUsername = trimmedUsername,
                ProfileUrl = existing?.ProfileUrl,
                DisplayName = normalizedInput.DisplayName,
                FolderWeights = existing?.FolderWeights ?? new Dictionary<int, double>(),
                WeightsUncurated = existing?.WeightsUncurated ?? true,
                LastCrawledUtc = normalizedInput.ForceRefresh || identityChanged ? null : existing?.LastCrawledUtc,
                UpdatedUtc = nowUtc,
            };

            _logger.LogInformation(
                "Upserting creator profile source for {CreatorSlug} on {Platform} with username {ProfileUsername}.",
                normalizedSlug,
                normalizedPlatform,
                trimmedUsername);

            await _sourceStore.UpsertAsync(upsertedSource, runToken).ConfigureAwait(false);
        }
    }

    /// <summary>Adds an account to an existing builder for the next profile run.</summary>
    /// <param name="slug">Builder slug.</param>
    /// <param name="platform">Account platform.</param>
    /// <param name="username">Account username.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An operator error, or null on success.</returns>
    public async Task<string?> AddAccountAsync(string slug, string platform, string username, CancellationToken cancellationToken = default)
    {
        var normalizedSlug = NormalizeKey(slug);
        var normalizedPlatform = NormalizeKey(platform);
        var trimmedUsername = username?.Trim() ?? string.Empty;
        if (normalizedSlug.Length == 0)
        {
            return "Enter a creator slug.";
        }

        if (trimmedUsername.Length == 0)
        {
            return "Enter a profile username.";
        }

        if (!AllowedPlatforms.Contains(normalizedPlatform))
        {
            return "Platform must be archidekt|moxfield.";
        }

        // Why: Suppressed builders cannot change their account memberships.
        if (await _suppressionGate.IsSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
        {
            return SuppressedCreatorError;
        }

        try
        {
            // Why: Leave the crawl stamp unset so the next Run fetches the new account's decks.
            await _sourceStore.AddAccountAsync(new CreatorProfileAccount
            {
                Slug = normalizedSlug,
                Platform = normalizedPlatform,
                Username = trimmedUsername,
                AddedUtc = _timeProvider.GetUtcNow()
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (DeckBuilderNotFoundException)
        {
            return "Run the profile once before adding accounts.";
        }
        catch (AccountAlreadyExistsException exception)
        {
            return exception.Message;
        }

        return null;
    }

    /// <summary>Removes an account and re-measures the builder using the remaining cached decks.</summary>
    /// <param name="slug">Builder slug.</param>
    /// <param name="platform">Account platform, which can be a legacy value.</param>
    /// <param name="username">Account username.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The operator error or the measurement of the remaining accounts.</returns>
    public async Task<AccountChangeResult> RemoveAccountAsync(string slug, string platform, string username, CancellationToken cancellationToken = default)
    {
        var normalizedSlug = NormalizeKey(slug);
        // Why: Removal would re-measure and save the profile even for a suppressed builder.
        if (await _suppressionGate.IsSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult(SuppressedCreatorError);
        }

        // Why: Blank account fields get the same feedback as an unknown account.
        if (string.IsNullOrWhiteSpace(platform) || string.IsNullOrWhiteSpace(username))
        {
            return new AccountChangeResult("No such account on this builder.");
        }

        try
        {
            bool removed = await _sourceStore.RemoveAccountAsync(normalizedSlug, platform, username, cancellationToken).ConfigureAwait(false);
            if (!removed)
            {
                return new AccountChangeResult("No such account on this builder.");
            }
        }
        catch (LastAccountException exception)
        {
            return new AccountChangeResult(exception.Message);
        }

        return await RemeasureAfterChangeAsync(normalizedSlug, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves or clears the owner's inclusion override for the next Crawl + Measure.</summary>
    /// <param name="slug">Creator profile slug.</param>
    /// <param name="deckId">ID of the cached deck.</param>
    /// <param name="included">Whether to include the deck. Null restores automatic selection.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>A save result or an error if the change is refused.</returns>
    public async Task<AccountChangeResult> SetDeckIncludedAsync(string slug, string deckId, bool? included, CancellationToken cancellationToken = default)
    {
        string normalizedSlug = NormalizeKey(slug);
        if (await IsNonblankSlugSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult(SuppressedCreatorError);
        }

        // Why: Blank deck IDs get the same feedback as unknown cached decks.
        if (normalizedSlug.Length == 0 || string.IsNullOrWhiteSpace(deckId) ||
            !await _curationStore.SetIncludedOverrideAsync(normalizedSlug, deckId.Trim(), included, cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult("No such deck on this builder.");
        }

        return new AccountChangeResult(null);
    }

    /// <summary>Imports a deck by URL for the next Crawl + Measure.</summary>
    /// <param name="slug">Creator profile slug.</param>
    /// <param name="deckUrl">Archidekt or Moxfield deck URL.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>A save result or the import error.</returns>
    public async Task<AccountChangeResult> AddManualDeckAsync(string slug, string deckUrl, CancellationToken cancellationToken = default)
    {
        string normalizedSlug = NormalizeKey(slug);
        if (await IsNonblankSlugSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult(SuppressedCreatorError);
        }

        if (normalizedSlug.Length == 0 || string.IsNullOrWhiteSpace(deckUrl))
        {
            return new AccountChangeResult("Enter a builder slug and an Archidekt or Moxfield deck URL.");
        }

        ManualDeckImportResult import = await _importManualDeckAsync(normalizedSlug, deckUrl.Trim(), cancellationToken).ConfigureAwait(false);
        if (import.Error is not null)
        {
            return new AccountChangeResult(import.Error);
        }

        return new AccountChangeResult(null);
    }

    /// <summary>Removes a manual deck from future measurements.</summary>
    /// <param name="slug">Creator profile slug.</param>
    /// <param name="deckId">ID of the manual deck.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>A save result or an error if the manual deck does not exist.</returns>
    public async Task<AccountChangeResult> RemoveManualDeckAsync(string slug, string deckId, CancellationToken cancellationToken = default)
    {
        string normalizedSlug = NormalizeKey(slug);
        if (await IsNonblankSlugSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult(SuppressedCreatorError);
        }

        // Why: A cached deck can exist without a manual row to remove.
        if (normalizedSlug.Length == 0 || string.IsNullOrWhiteSpace(deckId) ||
            !await _curationStore.RemoveManualDeckAsync(normalizedSlug, deckId.Trim(), cancellationToken).ConfigureAwait(false))
        {
            return new AccountChangeResult("No such manual deck on this builder.");
        }

        return new AccountChangeResult(null);
    }

    private async Task<AccountChangeResult> RemeasureAfterChangeAsync(
        string normalizedSlug,
        CancellationToken cancellationToken)
    {
        try
        {
            CreatorProfileSource? source = null;
            MeasuredStyleBuildResult? result = await BuildWithContinuationAsync<MeasuredStyleBuildResult?>(
                normalizedSlug,
                async runToken => source is null
                    ? null
                    : await _measureFromCacheAsync(normalizedSlug, source.Platform, runToken).ConfigureAwait(false),
                cancellationToken,
                async runToken =>
                {
                    // Why: The committed removal can promote a primary on another platform.
                    source = await _sourceStore.GetBySlugAsync(normalizedSlug, runToken).ConfigureAwait(false);
                }).ConfigureAwait(false);
            if (result is not null)
            {
                DeckTendenciesReport report = DeckTendenciesReportBuilder.Build(result.Samples, result.CardCategories, result.Baseline);
                return new AccountChangeResult(null, result.Profile, report);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Why: The page must distinguish a failed measurement after a commit from a refused change.
            throw new AccountRemovalMeasurementException(exception);
        }

        return new AccountChangeResult(null);
    }

    private async Task<TResult> BuildWithContinuationAsync<TResult>(
        string slug,
        Func<CancellationToken, Task<TResult>> buildAsync,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task> prepareAsync)
    {
        int totalTagsSaved = 0;
        for (int attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_runTimeout);
            CancellationToken runToken = timeoutCts.Token;

            // Why: Repeating source edits can reset crawl freshness and undo work completed by the first attempt.
            if (attempt == 1)
            {
                await prepareAsync(runToken).ConfigureAwait(false);
            }

            runToken.ThrowIfCancellationRequested();

            // Why: The tag resolver stamps cache writes with wall-clock UTC, independent of the profile clock.
            DateTimeOffset attemptStartedUtc = DateTimeOffset.UtcNow;
            try
            {
                TResult result = await buildAsync(runToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return result;
            }
            catch (OperationCanceledException exception) when (
                _cardTagCache is not null && timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // Why: The expired attempt token cannot read the cache, but the caller can still cancel the lookup.
                int tagsSaved = await _cardTagCache.CountFetchedSinceAsync(attemptStartedUtc, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                totalTagsSaved += tagsSaved;
                if (tagsSaved == 0 || attempt == MaxRunAttempts)
                {
                    if (totalTagsSaved > 0)
                    {
                        throw new CardTagProgressTimeoutException(attempt, totalTagsSaved, exception);
                    }

                    throw;
                }

                _logger.LogInformation(
                    "Continuing creator profile build for {CreatorSlug} after attempt {Attempt} saved {TagsSaved} card tags.",
                    slug, attempt, tagsSaved);
            }
        }
    }

    private sealed class CardTagProgressTimeoutException(int attempts, int tagsSaved, OperationCanceledException innerException)
        : OperationCanceledException(innerException.Message, innerException, innerException.CancellationToken)
    {
        internal int Attempts { get; } = attempts;
        internal int TagsSaved { get; } = tagsSaved;
    }

    private async Task<bool> IsNonblankSlugSuppressedAsync(string normalizedSlug, CancellationToken cancellationToken)
        // Why: The suppression gate requires a nonblank slug.
        => normalizedSlug.Length != 0 && await _suppressionGate.IsSuppressedAsync(normalizedSlug, cancellationToken).ConfigureAwait(false);

    private static string NormalizeKey(string? key)
        => (key ?? string.Empty).Trim().ToLowerInvariant();

    internal sealed class AccountRemovalMeasurementException(Exception innerException)
        : Exception("Could not re-measure the creator profile after removing an account.", innerException)
    {
    }

    internal static CreatorProfileViewModel BuildViewModel(
        CreatorProfileInputModel input,
        CreatorStyleProfile? profile = null,
        DeckTendenciesReport? report = null,
        string? errorMessage = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? validationErrors = null)
        => new()
        {
            Slug = input.Slug,
            Username = input.Username,
            DisplayName = input.DisplayName,
            Platform = string.IsNullOrWhiteSpace(input.Platform) ? "archidekt" : input.Platform,
            ForceRefresh = input.ForceRefresh,
            ErrorMessage = errorMessage,
            ValidationErrors = validationErrors ?? new Dictionary<string, IReadOnlyList<string>>(),
            Profile = profile,
            Report = report,
        };

    private static Func<string, string, CancellationToken, Task<MeasuredStyleBuildResult>> BindBuildDelegate(
        MeasuredStyleProfileBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return (slug, platform, cancellationToken) => builder.BuildDetailedAsync(slug, platform, cancellationToken);
    }
}
