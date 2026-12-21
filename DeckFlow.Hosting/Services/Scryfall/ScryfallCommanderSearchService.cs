using System;
using System.Collections.Generic;
using System.Linq;
using DeckFlow.Core.Integration.Scryfall;
using Microsoft.Extensions.Caching.Memory;
using Polly;
using Polly.Registry;
using RestSharp;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services.Http;

namespace DeckFlow.Web.Services;

/// <summary>
/// Encapsulates commander name search lookups for the web UI.
/// </summary>
public interface ICommanderSearchService
{
    /// <summary>
    /// Searches for commander names that match the query.
    /// </summary>
    /// <param name="query">Partial commander name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<string>> SearchAsync(string query, CancellationToken cancellationToken = default);
}

/// <summary>
/// Provides Scryfall-powered commander name suggestions.
/// </summary>
public sealed class ScryfallCommanderSearchService : ICommanderSearchService
{
    private const string CommanderLegendaryCachePrefix = "commander-legendary:";
    private const int SuggestionLimit = 20;
    private readonly IMemoryCache _cache;
    private readonly Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>> _executeAsync;

    internal ScryfallCommanderSearchService(
        IScryfallRestClientFactory scryfallRestClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        IMemoryCache cache,
        RestClient? restClientOverride = null,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>>? executeAsyncOverride = null)
    {
        ArgumentNullException.ThrowIfNull(scryfallRestClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(cache);
        var pipeline = pipelineProvider.GetPipeline<RestResponse>("scryfall") ?? ResiliencePipeline<RestResponse>.Empty;
        _cache = cache;
        var client = restClientOverride ?? scryfallRestClientFactory.Create();
        _executeAsync = executeAsyncOverride ?? ((request, cancellationToken) =>
            ScryfallThrottle.ExecuteAsync(
                ScryfallEndpoint.Search,
                token => pipeline.ExecuteAsync(
                    async pollyCt => await client.ExecuteAsync<ScryfallSearchResponse>(request, pollyCt).ConfigureAwait(false),
                    token).AsTask(),
                cancellationToken));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length < 2)
        {
            return Array.Empty<string>();
        }

        var cacheKey = $"{CommanderLegendaryCachePrefix}{query.Trim().ToLowerInvariant()}";
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<string>? cached) && cached is not null)
        {
            return cached;
        }

        var request = new RestRequest("cards/search", Method.Get);
        request.AddQueryParameter("q", $"is:commander type:legendary (type:creature or type:vehicle) name:{query}");
        request.AddQueryParameter("order", "name");
        request.AddQueryParameter("unique", "cards");
        request.AddQueryParameter("include_extras", "false");
        request.AddQueryParameter("include_multilingual", "false");

        var response = await _executeAsync(request, cancellationToken);
        if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
        {
            throw new HttpRequestException(
                $"Scryfall search returned HTTP {(int)response.StatusCode}.",
                null,
                response.StatusCode);
        }

        var names = response.Data?.Data?
            .Select(card => card.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(SuggestionLimit)
            .ToList() ?? new List<string>();

        _cache.Set(cacheKey, names, TimeSpan.FromMinutes(10));
        return names;
    }
}
