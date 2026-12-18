using System.Text.Json;
using System.Text.RegularExpressions;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Models.CutLab;
using Microsoft.Extensions.Caching.Memory;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Result of an EDHREC commander-theme lookup.</summary>
/// <param name="Themes">Themes returned by EDHREC.</param>
/// <param name="IsUnavailable">Whether the upstream result was unavailable.</param>
public sealed record EdhrecThemeResult(
    IReadOnlyList<CutLabCommanderTheme> Themes,
    bool IsUnavailable);

/// <summary>Result of an EDHREC commander-theme card lookup.</summary>
/// <param name="Names">Deduplicated card names returned by EDHREC.</param>
/// <param name="Succeeded">Whether EDHREC supplied a usable theme page.</param>
public sealed record EdhrecThemeCardNamesResult(
    IReadOnlyList<string> Names,
    bool Succeeded);

/// <summary>Loads commander themes and their cards from EDHREC's static JSON pages.</summary>
public interface IEdhrecCommanderThemeService
{
    /// <summary>Gets ordered commander themes, returning unavailable data on upstream failure.</summary>
    Task<EdhrecThemeResult> GetCommanderThemesAsync(string commanderName, CancellationToken cancellationToken = default);
    /// <summary>Gets deduplicated card names and fetch availability for one commander theme.</summary>
    Task<EdhrecThemeCardNamesResult> GetThemeCardNamesAsync(string commanderName, string themeSlug, CancellationToken cancellationToken = default);
}

/// <summary>Fail-open EDHREC theme source with bounded response parsing and memory caching.</summary>
public sealed partial class EdhrecCommanderThemeService : IEdhrecCommanderThemeService, IDisposable
{
    // Why: planning retained these product defaults for unobtrusive initial selection.
    internal const double PreselectMinimumShare = 0.05;
    // Why: planning retained these product defaults for unobtrusive initial selection.
    internal const int PreselectMaximumThemes = 3;
    internal const int MaxResponseBytes = 4 * 1024 * 1024;
    // Why: HttpClient bounds response bytes; this remains a defense against unexpectedly large text.
    internal const int MaxResponseCharacters = 4 * 1024 * 1024;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan UnavailableCacheDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan EmptyThemeCardCacheDuration = TimeSpan.FromMinutes(5);
    // Why: transient upstream failures should retain a recently known-good disk response, but never indefinitely stale EDHREC data.
    internal static readonly TimeSpan DiskCacheFallbackMaxAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan DiskCacheSweepMinimumInterval = TimeSpan.FromMinutes(5);
    // Why: bound total shared work across HTTP retries even after every waiter leaves.
    internal static readonly TimeSpan ThemeFlightTimeout = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _serviceCancellation = new();
    private int _disposed;
    private readonly RestClient _client;

    // Why: Bound transient flight bookkeeping independently of request volume.
    private readonly SemaphoreSlim _themeFlightCapacity = new(32, 32);

    private readonly Dictionary<string, Task<EdhrecThemeCardNamesResult>> _themeFlights = new(StringComparer.Ordinal);

    private readonly ResiliencePipeline<RestResponse> _pipeline;

    private readonly IMemoryCache _memoryCache;

    private readonly ILogger<EdhrecCommanderThemeService>? _logger;

    private readonly string _cacheRoot;

    private int _cacheWriteFailureLogged;

    private long _lastCacheSweepUtcTicks;

    /// <summary>Creates an EDHREC service using the named client and resilience pipeline.</summary>
    public EdhrecCommanderThemeService(IHttpClientFactory httpClientFactory, ResiliencePipelineProvider<string> pipelineProvider, IMemoryCache memoryCache, IWebHostEnvironment environment, ILogger<EdhrecCommanderThemeService>? logger = null)
        : this(httpClientFactory, pipelineProvider, memoryCache, environment, TimeProvider.System, logger)
    {
    }

    internal EdhrecCommanderThemeService(IHttpClientFactory httpClientFactory, ResiliencePipelineProvider<string> pipelineProvider, IMemoryCache memoryCache, IWebHostEnvironment environment, TimeProvider timeProvider, ILogger<EdhrecCommanderThemeService>? logger = null)
        : this(httpClientFactory, pipelineProvider, memoryCache, GetContentRootPath(environment), timeProvider, logger)
    {
    }

    private static string GetContentRootPath(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.ContentRootPath;
    }

    // Why: keep the environment constructor available for web DI and explicit clock injection in tests.
    internal EdhrecCommanderThemeService(IHttpClientFactory httpClientFactory, ResiliencePipelineProvider<string> pipelineProvider, IMemoryCache memoryCache, string contentRootPath, TimeProvider timeProvider, ILogger<EdhrecCommanderThemeService>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _client = new RestClient(httpClientFactory.CreateClient("edhrec"));
        _pipeline = pipelineProvider.GetPipeline<RestResponse>("edhrec") ?? ResiliencePipeline<RestResponse>.Empty;
        _memoryCache = memoryCache;
        _logger = logger;
        _cacheRoot = Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("MTG_DATA_DIR") ?? Path.Combine(contentRootPath, "..", "artifacts"), "edhrec-themes"));
    }

    /// <inheritdoc />
    public async Task<EdhrecThemeResult> GetCommanderThemesAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string slug = EdhrecCardLookup.Slugify(commanderName);
        string cacheKey = "cutlab:edhrec:themes:" + slug;

        if (!IsValidSlug(slug))
        {
            _logger?.LogWarning("Rejected invalid EDHREC commander slug for {CommanderName}", commanderName);
            return CacheUnavailableResult(cacheKey);
        }

        if (_memoryCache.TryGetValue<EdhrecThemeResult>(cacheKey, out EdhrecThemeResult? cached) && cached is not null)
        {
            return cached;
        }

        FetchResult fetchResult = await FetchAsync($"commanders/{slug}.json", slug + ".json", cancellationToken).ConfigureAwait(false);
        string? body = fetchResult.Body;

        if (body is null)
        {
            return CacheUnavailableResult(cacheKey);
        }

        try
        {
            using var document = JsonDocument.Parse(body);

            if (!document.RootElement.TryGetProperty("panels", out JsonElement panels) ||
                !panels.TryGetProperty("taglinks", out JsonElement tags) ||
                tags.ValueKind != JsonValueKind.Array)
            {
                return CacheUnavailableResult(cacheKey);
            }

            List<CutLabCommanderTheme> themes = tags
                .EnumerateArray()
                .Where(tag => tag.ValueKind == JsonValueKind.Object)
                .Select(tag => new CutLabCommanderTheme
                {
                    Slug = tag.TryGetProperty("slug", out JsonElement slugElement) ? slugElement.GetString() ?? string.Empty : string.Empty,
                    DisplayName = tag.TryGetProperty("value", out JsonElement displayNameElement) ? displayNameElement.GetString() ?? string.Empty : string.Empty,
                    DeckCount = tag.TryGetProperty("count", out JsonElement deckCountElement) && deckCountElement.TryGetInt32(out int deckCount) ? deckCount : 0,
                })
                .Where(theme => IsValidSlug(theme.Slug) && !string.IsNullOrWhiteSpace(theme.DisplayName))
                .OrderByDescending(theme => theme.DeckCount)
                .ThenBy(theme => theme.Slug, StringComparer.Ordinal)
                .DistinctBy(theme => theme.Slug, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var parsed = new EdhrecThemeResult(themes, false);
            _memoryCache.Set(cacheKey, parsed, CacheDuration);
            return parsed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "EDHREC commander page had an unexpected JSON shape");
            return CacheUnavailableResult(cacheKey);
        }
    }

    private EdhrecThemeResult CacheUnavailableResult(string cacheKey)
    {
        var unavailable = new EdhrecThemeResult([], true);
        _memoryCache.Set(cacheKey, unavailable, UnavailableCacheDuration);
        return unavailable;
    }

    /// <inheritdoc />
    public async Task<EdhrecThemeCardNamesResult> GetThemeCardNamesAsync(string commanderName, string themeSlug, CancellationToken cancellationToken = default)
    {
        string key = $"{EdhrecCardLookup.Slugify(commanderName)}:{themeSlug}";
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _themeFlightCapacity.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task<EdhrecThemeCardNamesResult> flight;
        TaskCompletionSource<EdhrecThemeCardNamesResult>? owner = null;
        lock (_themeFlights)
        {
            if (_themeFlights.TryGetValue(key, out flight!))
            {
                _themeFlightCapacity.Release();
            }
            else
            {
                owner = new(TaskCreationOptions.RunContinuationsAsynchronously);
                flight = owner.Task;
                _themeFlights.Add(key, flight);
            }
        }

        if (owner is not null)
        {
            _ = CompleteThemeFlightAsync(key, commanderName, themeSlug, owner);
        }

        // Why: A cancelled waiter must not cancel another request's shared fetch.
        return await flight.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task CompleteThemeFlightAsync(string key, string commanderName, string themeSlug,
        TaskCompletionSource<EdhrecThemeCardNamesResult> completion)
    {
        EdhrecThemeCardNamesResult? result = null;
        Exception? failure = null;
        try
        {
            using var timeout = new CancellationTokenSource(ThemeFlightTimeout, _timeProvider);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_serviceCancellation.Token, timeout.Token);
            result = await LoadThemeCardNamesAsync(commanderName, themeSlug, lifetime.Token).ConfigureAwait(false);
            lifetime.Token.ThrowIfCancellationRequested();
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            lock (_themeFlights)
            {
                _themeFlights.Remove(key);
            }

            _themeFlightCapacity.Release();
        }

        // Why: callers observing completion must also observe released capacity and no stale flight.
        if (failure is OperationCanceledException ||
            failure is ObjectDisposedException && Volatile.Read(ref _disposed) != 0)
        {
            // Why: only a waiter's own token may cancel it; service-owned cancellation fails open.
            completion.TrySetResult(new([], false));
        }
        else if (failure is not null)
        {
            completion.TrySetException(failure);
        }
        else
        {
            completion.TrySetResult(result!);
        }
    }

    /// <summary>Cancels service-owned work when the application disposes this singleton.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _serviceCancellation.Cancel();
        _serviceCancellation.Dispose();
        _client.Dispose();
    }

    private async Task<EdhrecThemeCardNamesResult> LoadThemeCardNamesAsync(string commanderName, string themeSlug, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string commanderSlug = EdhrecCardLookup.Slugify(commanderName);

        if (!IsValidSlug(commanderSlug) || !IsValidSlug(themeSlug))
        {
            return new([], true);
        }

        string cacheKey = $"cutlab:edhrec:themecards:{commanderSlug}:{themeSlug}";

        if (_memoryCache.TryGetValue<IReadOnlyList<string>>(cacheKey, out IReadOnlyList<string>? cached) && cached is not null)
        {
            return new(cached, true);
        }

        FetchResult fetchResult = await FetchAsync($"commanders/{commanderSlug}/{themeSlug}.json", commanderSlug + "__" + themeSlug + ".json", cancellationToken).ConfigureAwait(false);
        string? body = fetchResult.Body;

        if (body is null)
        {
            if (fetchResult.Succeeded)
            {
                // Why: an absent theme page is a legitimate result; cache it briefly to avoid repeated requests.
                _memoryCache.Set(cacheKey, Array.Empty<string>(), EmptyThemeCardCacheDuration);
            }

            return new([], fetchResult.Succeeded);
        }

        try
        {
            using var document = JsonDocument.Parse(body);

            if (!document.RootElement.TryGetProperty("container", out JsonElement container) ||
                !container.TryGetProperty("json_dict", out JsonElement dictionary) ||
                !dictionary.TryGetProperty("cardlists", out JsonElement cardLists) ||
                cardLists.ValueKind != JsonValueKind.Array)
            {
                return new([], false);
            }

            IReadOnlyList<string> parsed = cardLists
                .EnumerateArray()
                .Where(cardList => cardList.ValueKind == JsonValueKind.Object &&
                    cardList.TryGetProperty("cardviews", out JsonElement cardViews) &&
                    cardViews.ValueKind == JsonValueKind.Array)
                .SelectMany(cardList => cardList.GetProperty("cardviews").EnumerateArray())
                .Where(card => card.ValueKind == JsonValueKind.Object && card.TryGetProperty("name", out _))
                .Select(card => card.GetProperty("name").GetString())
                .Where(cardName => !string.IsNullOrWhiteSpace(cardName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Cast<string>()
                .ToList();

            if (cardLists.GetArrayLength() > 0 && parsed.Count == 0)
            {
                return new([], false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Why: a parsed empty card list is a legitimate result; cache it briefly to avoid request storms.
            _memoryCache.Set(cacheKey, parsed, parsed.Count > 0 ? CacheDuration : EmptyThemeCardCacheDuration);
            return new(parsed, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "EDHREC theme page had an unexpected JSON shape");
            return new([], false);
        }
    }

    internal static IReadOnlyList<CutLabCommanderTheme> SelectDefaultThemes(IReadOnlyList<CutLabCommanderTheme> themes)
    {
        var total = themes.Sum(x => x.DeckCount);
        return total <= 0 ? [] : themes.Where(x => (double)x.DeckCount / total >= PreselectMinimumShare).Take(PreselectMaximumThemes).ToList();
    }

    private async Task<FetchResult> FetchAsync(string resource, string fileName, CancellationToken cancellationToken)
    {
        CacheEntry? cached = null;
        try
        {
            var cachePath = GetCachePath(fileName);
            cached = ReadCache(cachePath);
            var request = new RestRequest(resource, Method.Get);
            if (!string.IsNullOrWhiteSpace(cached?.ETag))
            {
                request.AddHeader("If-None-Match", cached.ETag);
            }

            var response = await _pipeline.ExecuteAsync(async ct => await _client.ExecuteAsync(request, ct).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if ((int)response.StatusCode == 304 && cached is not null)
            {
                // Why: revalidation confirms this entry remains fresh, so retain its offline fallback.
                RefreshCacheFreshness(cachePath);
                return new(cached.Body, true);
            }

            if ((int)response.StatusCode == 403 && response.Content?.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase) == true)
            {
                _logger?.LogDebug("EDHREC page absent: {Resource}", resource);
                return new(null, true);
            }

            if (!response.IsSuccessful)
            {
                return FromCachedBody(cached);
            }

            if (string.IsNullOrWhiteSpace(response.Content) || response.Content.Length > MaxResponseCharacters)
            {
                return FromCachedBody(cached);
            }

            string? eTag = response.Headers?
                .FirstOrDefault(header => string.Equals(header.Name, "ETag", StringComparison.OrdinalIgnoreCase))?
                .Value?
                .ToString();
            cancellationToken.ThrowIfCancellationRequested();
            WriteCache(cachePath, new CacheEntry(response.Content, eTag, DateTimeOffset.UtcNow));
            return new(response.Content, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "EDHREC fetch failed for {Resource}", resource);
            return FromCachedBody(cached);
        }
    }

    private static string? GetUsableCachedBody(CacheEntry? cached)
        => cached is not null && DateTimeOffset.UtcNow - cached.WrittenAtUtc <= DiskCacheFallbackMaxAge ? cached.Body : null;

    private static FetchResult FromCachedBody(CacheEntry? cached)
    {
        string? body = GetUsableCachedBody(cached);
        return new(body, body is not null);
    }

    internal static bool IsValidSlug(string slug) => SlugPattern().IsMatch(slug);

    private string GetCachePath(string fileName)
    {
        string path = Path.GetFullPath(Path.Combine(_cacheRoot, fileName));

        if (!path.StartsWith(_cacheRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("EDHREC cache path escaped its root.");
        }

        return path;
    }

    private CacheEntry? ReadCache(string path)
    {
        try
        {
            CacheEntry? entry = File.Exists(path) ? JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path)) : null;
            string freshnessPath = path + ".fresh";
            if (entry is not null && File.Exists(freshnessPath))
            {
                DateTimeOffset freshness = File.GetLastWriteTimeUtc(freshnessPath);
                if (freshness > entry.WrittenAtUtc) entry = entry with { WrittenAtUtc = freshness };
            }

            return entry;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Unable to read EDHREC disk cache");
            return null;
        }
    }

    private void RefreshCacheFreshness(string path)
    {
        try
        {
            // Why: touch the body first so a failed touch cannot leave a fresh marker over stale data.
            // A zero-byte marker extends fallback without serializing the cached response again.
            string freshnessPath = path + ".fresh";
            DateTime now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(path, now);
            using (File.Open(freshnessPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)) { }
            File.SetLastWriteTimeUtc(freshnessPath, now);
            SweepExpiredCacheEntries();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogDebug(ex, "Unable to refresh EDHREC disk cache freshness");
        }
    }

    private void WriteCache(string path, CacheEntry entry)
    {
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(_cacheRoot);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entry));
            File.Move(temporaryPath, path, overwrite: true);
            SweepExpiredCacheEntries();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporaryPath); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            if (Interlocked.Exchange(ref _cacheWriteFailureLogged, 1) == 0)
            {
                _logger?.LogWarning(ex, "Unable to write EDHREC disk cache");
            }
        }
    }

    private void SweepExpiredCacheEntries()
    {
        DateTime now = DateTime.UtcNow;
        long previousSweepTicks = Interlocked.Read(ref _lastCacheSweepUtcTicks);

        if (previousSweepTicks != 0 && now.Ticks - previousSweepTicks < DiskCacheSweepMinimumInterval.Ticks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastCacheSweepUtcTicks, now.Ticks, previousSweepTicks) != previousSweepTicks)
        {
            return;
        }

        try
        {
            foreach (var cachePath in Directory.EnumerateFiles(_cacheRoot, "*.json").Concat(Directory.EnumerateFiles(_cacheRoot, "*.tmp")).Concat(Directory.EnumerateFiles(_cacheRoot, "*.fresh")))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(cachePath) < now - DiskCacheFallbackMaxAge)
                    {
                        File.Delete(cachePath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger?.LogDebug(ex, "Unable to evict expired EDHREC disk cache entry");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Unable to sweep expired EDHREC disk cache entries");
        }
    }
    /// <summary>Stores an EDHREC response body, validator, and write time for conditional theme requests.</summary>
    private sealed record CacheEntry(string Body, string? ETag, DateTimeOffset WrittenAtUtc);
    /// <summary>Distinguishes a successful EDHREC theme fetch from a fail-open response with no body.</summary>
    private sealed record FetchResult(string? Body, bool Succeeded);

    [GeneratedRegex("^[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}

/// <summary>
/// Null-object fallback used when no <see cref="IEdhrecCommanderThemeService"/> is supplied (e.g.
/// direct-construction tests). Always reports the commander-theme lookup as unavailable, matching
/// the fail-open "EDHREC could not be reached" branch.
/// </summary>
internal sealed class NullEdhrecCommanderThemeService : IEdhrecCommanderThemeService
{
    public static NullEdhrecCommanderThemeService Instance { get; } = new();

    public Task<EdhrecThemeResult> GetCommanderThemesAsync(string commanderName, CancellationToken cancellationToken = default)
        => Task.FromResult(new EdhrecThemeResult([], true));

    public Task<EdhrecThemeCardNamesResult> GetThemeCardNamesAsync(string commanderName, string themeSlug, CancellationToken cancellationToken = default)
        => Task.FromResult(new EdhrecThemeCardNamesResult([], false));
}
