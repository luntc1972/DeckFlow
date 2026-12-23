using System.Text.Json;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// <see cref="ICategoryKnowledgeReader"/> over the site's keyed, read-only category knowledge API.
/// Every failure is recorded on the run's <see cref="ICategoryKnowledgeHealth"/> before it surfaces,
/// so a consumer that swallows the exception still leaves the run marked incomplete.
/// </summary>
public sealed class CategoryKnowledgeHttpReader : ICategoryKnowledgeReader, IDisposable
{
    /// <summary>Route used by each reader method; the contract test keeps it in step with the controller.</summary>
    internal static readonly IReadOnlyDictionary<string, string> RouteByMethod = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(GetProcessedDeckCountAsync)] = CategoryKnowledgeApiRoutes.ProcessedDeckCount,
        [nameof(GetCommanderDeckCountAsync)] = CategoryKnowledgeApiRoutes.CommanderDeckCount,
        [nameof(GetCategoryRowsForCommanderAsync)] = CategoryKnowledgeApiRoutes.CommanderRows,
        [nameof(GetCategoryDeckCountsForCommanderAsync)] = CategoryKnowledgeApiRoutes.CommanderCategoryDeckCounts,
        [nameof(GetCategoriesAsync)] = CategoryKnowledgeApiRoutes.CardCategories,
        [nameof(GetCategoryDeckCountsAsync)] = CategoryKnowledgeApiRoutes.CardCategoryDeckCounts,
        [nameof(GetCardDeckTotalsAsync)] = CategoryKnowledgeApiRoutes.CardDeckTotals,
        [nameof(GetCategoriesForNamesAsync)] = CategoryKnowledgeApiRoutes.CategoriesForNames,
        [nameof(GetBoardRolesForNamesAsync)] = CategoryKnowledgeApiRoutes.BoardRolesForNames,
    };

    /// <summary>JSON settings matching the site's MVC output (web defaults).</summary>
    // Why: the site always writes every member, so a missing or null one means a broken body. Without these flags
    // `{}` reads as count 0 and a null row list surfaces later as a NullReferenceException instead of BadResponse.
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    private readonly CategoryKnowledgeApiClientOptions _options;
    private readonly ResiliencePipeline<RestResponse> _pipeline;
    private readonly ICategoryKnowledgeHealth _health;
    private readonly ILogger<CategoryKnowledgeHttpReader>? _logger;
    private readonly RestClient _client;

    /// <summary>
    /// Creates the reader.
    /// </summary>
    /// <param name="options">Base URL and owner key.</param>
    /// <param name="pipelines">Provider holding the <c>category-knowledge-api</c> pipeline.</param>
    /// <param name="health">Run-wide failure latch.</param>
    /// <param name="logger">Optional logger; never receives the key.</param>
    public CategoryKnowledgeHttpReader(
        CategoryKnowledgeApiClientOptions options,
        ResiliencePipelineProvider<string> pipelines,
        ICategoryKnowledgeHealth health,
        ILogger<CategoryKnowledgeHttpReader>? logger = null)
        : this(options, pipelines, health, logger, handler: null)
    {
    }

    internal CategoryKnowledgeHttpReader(
        CategoryKnowledgeApiClientOptions options,
        ResiliencePipelineProvider<string> pipelines,
        ICategoryKnowledgeHealth health,
        ILogger<CategoryKnowledgeHttpReader>? logger,
        HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(health);
        _options = options;

        // Why: no Empty fallback; a missing pipeline is a wiring bug and must fail loudly.
        _pipeline = pipelines.GetPipeline<RestResponse>(CategoryKnowledgeApiPipeline.Name);
        _health = health;
        _logger = logger;
        _client = CategoryKnowledgeApiTransport.NewClient(options, handler);
    }

    /// <summary>Not served by the API (no deck-level rows cross it).</summary>
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Per-card category rows are not available from the category knowledge API.");

    /// <inheritdoc />
    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => await GetCommanderRowsAsync(commanderName, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRows);
        var rows = await GetCommanderRowsAsync(commanderName, cancellationToken);

        // Why: long arithmetic so int.MaxValue does not wrap to a negative Take; mirrors the local repository overload.
        return rows.Count <= (long)maxRows + 1 ? rows : rows.Take(maxRows + 1).ToArray();
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => GetAsync<IReadOnlyDictionary<string, int>>(nameof(GetCategoryDeckCountsForCommanderAsync), ("commander", commanderName), cancellationToken);

    /// <inheritdoc />
    public async Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
        => (await GetAsync<CountResponse>(nameof(GetProcessedDeckCountAsync), null, cancellationToken)).Count;

    /// <inheritdoc />
    public async Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
        => (await GetAsync<CountResponse>(nameof(GetCommanderDeckCountAsync), ("commander", commanderName), cancellationToken)).Count;

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
        => GetAsync<IReadOnlyList<string>>(nameof(GetCategoriesAsync), ("card", cardName), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
        => GetAsync<IReadOnlyDictionary<string, int>>(nameof(GetCategoryDeckCountsAsync), ("card", cardName), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
        => PostNamesAsync<string>(RouteByMethod[nameof(GetCategoriesForNamesAsync)],
            new CategoriesForNamesRequest(cardNames.ToArray(), null, null), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default)
        => PostNamesAsync<string>(RouteByMethod[nameof(GetCategoriesForNamesAsync)],
            new CategoriesForNamesRequest(cardNames.ToArray(), options.MinimumObservationShare, options.MaximumCategoriesPerCard), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
        => PostNamesAsync<BoardCategoryRole>(RouteByMethod[nameof(GetBoardRolesForNamesAsync)],
            new BoardRolesForNamesRequest(cardNames.ToArray(), board, options?.MinimumDistinctDecks,
                options?.MinimumRoleShare, options?.MaximumRolesPerCard), cancellationToken);

    /// <inheritdoc />
    public async Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        var route = RouteByMethod[nameof(GetCardDeckTotalsAsync)];
        var totals = await SendAsync<CardDeckTotals>(route, () =>
        {
            var request = NewRequest(route, Method.Get).AddQueryParameter("card", cardName);
            return string.IsNullOrWhiteSpace(boardFilter) ? request : request.AddQueryParameter("board", boardFilter);
        }, cancellationToken);

        // Why: the local repository keys boards case-insensitively; JSON drops the comparer.
        return totals with { BoardDeckCounts = new Dictionary<string, int>(totals.BoardDeckCounts, StringComparer.OrdinalIgnoreCase) };
    }

    /// <summary>Disposes the underlying REST client.</summary>
    public void Dispose() => _client.Dispose();

    private async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCommanderRowsAsync(string commanderName, CancellationToken cancellationToken)
    {
        var response = await GetAsync<CommanderRowsResponse>(nameof(GetCategoryRowsForCommanderAsync), ("commander", commanderName), cancellationToken);
        if (response.Truncated)
        {
            _health.RecordWarning($"commander rows truncated for {commanderName}");
            _logger?.LogWarning("Category knowledge API returned truncated rows for {Commander}", commanderName);
        }

        return response.Rows;
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<T>>> PostNamesAsync<T>(
        string route, object body, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(body, JsonOptions);
        var lookup = await SendAsync<Dictionary<string, IReadOnlyList<T>>>(
            route,
            () => NewRequest(route, Method.Post).AddStringBody(json, ContentType.Json),
            cancellationToken);

        // Why: the reader contract keys this map case-insensitively; JSON drops the comparer.
        return new Dictionary<string, IReadOnlyList<T>>(lookup, StringComparer.OrdinalIgnoreCase);
    }

    private Task<T> GetAsync<T>(string method, (string Name, string Value)? query, CancellationToken cancellationToken)
    {
        var route = RouteByMethod[method];
        return SendAsync<T>(route, () =>
        {
            var request = NewRequest(route, Method.Get);
            return query is { } parameter ? request.AddQueryParameter(parameter.Name, parameter.Value) : request;
        }, cancellationToken);
    }

    private RestRequest NewRequest(string route, Method method)
        => CategoryKnowledgeApiTransport.NewRequest(_options, route, method);

    private async Task<T> SendAsync<T>(string route, Func<RestRequest> createRequest, CancellationToken cancellationToken)
    {
        RestResponse response;
        try
        {
            response = await CategoryKnowledgeApiTransport.ExecuteAsync(_client, _pipeline, createRequest, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Record(CategoryKnowledgeUnavailableReason.CallerTimeout, route, "cancelled by caller");
            throw;
        }
        catch (TimeoutRejectedException ex)
        {
            throw Fail(CategoryKnowledgeUnavailableReason.Timeout, route, "timed out", ex);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(CategoryKnowledgeUnavailableReason.Unreachable, route, "transport failure", ex);
        }

        if (!response.IsSuccessful)
        {
            var reason = CategoryKnowledgeApiTransport.Classify(response);
            if (reason == CategoryKnowledgeUnavailableReason.Redirected)
            {
                throw Fail(reason, route, CategoryKnowledgeApiTransport.DescribeRedirect(response), null);
            }

            throw Fail(reason, route, $"HTTP {(int)response.StatusCode}", response.ErrorException);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(response.Content ?? string.Empty, JsonOptions)
                ?? throw Fail(CategoryKnowledgeUnavailableReason.BadResponse, route, "empty body", null);
        }
        catch (JsonException ex)
        {
            throw Fail(CategoryKnowledgeUnavailableReason.BadResponse, route, "unreadable body", ex);
        }
    }

    private CategoryKnowledgeUnavailableException Fail(CategoryKnowledgeUnavailableReason reason, string route, string detail, Exception? inner)
    {
        Record(reason, route, detail);
        return new CategoryKnowledgeUnavailableException(reason, $"Category knowledge API {route} unavailable: {reason} ({detail}).", inner);
    }

    // Why: the key header and any raw redirect target stay out of the latch and the log.
    private void Record(CategoryKnowledgeUnavailableReason reason, string route, string detail)
    {
        _health.RecordFailure($"{route}: {reason} ({detail})");
        _logger?.LogWarning("Category knowledge API {Route} failed: {Reason} ({Detail})", route, reason, detail);
    }
}
