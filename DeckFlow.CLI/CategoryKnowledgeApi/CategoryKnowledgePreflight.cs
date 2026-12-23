using System.Text.Json;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Checks once, with a cold-start-tolerant budget, that the category knowledge API answers with this key.
/// Uses its own request and pipeline, not <see cref="CategoryKnowledgeHttpReader"/>'s short one.
/// </summary>
public sealed class CategoryKnowledgePreflight : IDisposable
{
    private readonly CategoryKnowledgeApiClientOptions _options;
    private readonly ResiliencePipeline<RestResponse> _pipeline;
    private readonly ICategoryKnowledgeHealth _health;
    private readonly ILogger<CategoryKnowledgePreflight>? _logger;
    private readonly RestClient _client;

    /// <summary>
    /// Creates the preflight.
    /// </summary>
    /// <param name="options">Base URL and owner key.</param>
    /// <param name="pipelines">Provider holding the <c>category-knowledge-api-preflight</c> pipeline.</param>
    /// <param name="health">Run-wide failure latch; a failed preflight records on it.</param>
    /// <param name="logger">Optional logger; never receives the key.</param>
    public CategoryKnowledgePreflight(
        CategoryKnowledgeApiClientOptions options,
        ResiliencePipelineProvider<string> pipelines,
        ICategoryKnowledgeHealth health,
        ILogger<CategoryKnowledgePreflight>? logger = null)
        : this(options, pipelines, health, logger, handler: null)
    {
    }

    internal CategoryKnowledgePreflight(
        CategoryKnowledgeApiClientOptions options,
        ResiliencePipelineProvider<string> pipelines,
        ICategoryKnowledgeHealth health,
        ILogger<CategoryKnowledgePreflight>? logger,
        HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(health);
        _options = options;
        _pipeline = pipelines.GetPipeline<RestResponse>(CategoryKnowledgeApiPipeline.PreflightName);
        _health = health;
        _logger = logger;
        _client = CategoryKnowledgeApiTransport.NewClient(options, handler);
    }

    /// <summary>
    /// Calls <c>processed-deck-count</c> once and reports whether the API is usable.
    /// </summary>
    /// <param name="cancellationToken">Token used to cancel the check.</param>
    public async Task<CategoryKnowledgePreflightResult> RunAsync(CancellationToken cancellationToken = default)
    {
        const string route = CategoryKnowledgeApiRoutes.ProcessedDeckCount;
        RestResponse response;
        try
        {
            response = await CategoryKnowledgeApiTransport.ExecuteAsync(
                _client,
                _pipeline,
                () => CategoryKnowledgeApiTransport.NewRequest(_options, route, Method.Get),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _health.RecordFailure($"preflight: {CategoryKnowledgeUnavailableReason.CallerTimeout} (cancelled by caller)");
            throw;
        }
        catch (TimeoutRejectedException)
        {
            return Fail(CategoryKnowledgeUnavailableReason.Timeout, $"no response from {_options.BaseUrl} within {CategoryKnowledgeApiPipeline.PreflightTimeout.TotalSeconds:0} s");
        }

        if (!response.IsSuccessful)
        {
            var reason = CategoryKnowledgeApiTransport.Classify(response);
            return Fail(reason, Describe(reason, response));
        }

        CountResponse? count;
        try
        {
            count = JsonSerializer.Deserialize<CountResponse>(response.Content ?? string.Empty, CategoryKnowledgeHttpReader.JsonOptions);
        }
        catch (JsonException)
        {
            count = null;
        }

        if (count is null)
        {
            return Fail(CategoryKnowledgeUnavailableReason.BadResponse, $"{_options.BaseUrl} answered with an unreadable body");
        }

        return new CategoryKnowledgePreflightResult(true, null, $"Category knowledge API reachable: {count.Count} processed decks.");
    }

    /// <summary>Disposes the underlying REST client.</summary>
    public void Dispose() => _client.Dispose();

    private string Describe(CategoryKnowledgeUnavailableReason reason, RestResponse response) => reason switch
    {
        CategoryKnowledgeUnavailableReason.Redirected => CategoryKnowledgeApiTransport.DescribeRedirect(response),
        CategoryKnowledgeUnavailableReason.Unreachable => $"could not reach {_options.BaseUrl}",
        CategoryKnowledgeUnavailableReason.KeyRejectedOrDark =>
            $"{_options.BaseUrl} returned 404: check {CategoryKnowledgeApiClientOptions.KeyEnvVar} matches the site's value and that the site has it set",
        _ => $"{_options.BaseUrl} returned HTTP {(int)response.StatusCode}",
    };

    private CategoryKnowledgePreflightResult Fail(CategoryKnowledgeUnavailableReason reason, string detail)
    {
        _health.RecordFailure($"preflight: {reason} ({detail})");
        _logger?.LogWarning("Category knowledge preflight failed: {Reason} ({Detail})", reason, detail);
        return new CategoryKnowledgePreflightResult(false, reason, $"Category knowledge API unavailable: {detail}.");
    }
}
