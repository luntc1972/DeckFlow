using System.Runtime.ExceptionServices;
using System.Text.Json;
using DeckFlow.Core.Integration;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.Web.Services.Edhrec;

/// <summary>Fetches commander card lists directly from EDHREC.</summary>
public sealed class EdhrecCommanderCardListSource : IEdhrecCommanderCardListSource, IDisposable
{
    // Why: Keep the pre-December slugs in tier-number order. EDHREC still serves them (2026-12-18: old slugs 200, December slugs 403).
    private static readonly string[] BracketSlugs = ["exhibition", "core", "upgraded", "optimized", "cedh"];

    private readonly RestClient _client;
    private readonly ResiliencePipeline<RestResponse> _pipeline;
    private readonly ILogger<EdhrecCommanderCardListSource>? _logger;

    /// <summary>Creates a source using the registered EDHREC client and commander card-list pipeline.</summary>
    /// <param name="httpClientFactory">The factory for named HTTP clients.</param>
    /// <param name="pipelineProvider">The provider for named resilience pipelines.</param>
    /// <param name="logger">An optional logger for upstream failures.</param>
    public EdhrecCommanderCardListSource(
        IHttpClientFactory httpClientFactory, ResiliencePipelineProvider<string> pipelineProvider,
        ILogger<EdhrecCommanderCardListSource>? logger = null)
    {
        _pipeline = pipelineProvider.GetPipeline<RestResponse>(ResiliencePipelineFactory.EdhrecCommanderCardsPipeline);
        _client = new RestClient(httpClientFactory.CreateClient("edhrec"), disposeHttpClient: true);
        _logger = logger;
    }

    /// <summary>Maps a sealed bracket number to its EDHREC slug.</summary>
    /// <param name="bracket">The sealed bracket number, when available.</param>
    /// <returns>A supported bracket slug, or <see langword="null"/> for the unfiltered page.</returns>
    public static string? GetBracketSlug(int? bracket) =>
        bracket is int number && number >= 1 && number <= BracketSlugs.Length ? BracketSlugs[number - 1] : null;

    /// <inheritdoc/>
    public async Task<EdhrecCommanderCardListResult> GetCardListsAsync(
        IReadOnlyList<string> commanderNames, string? bracketSlug = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commanderNames);
        cancellationToken.ThrowIfCancellationRequested();
        if (commanderNames.Count > 1)
        {
            return new() { UnavailableReason = "multi-commander runs are not supported" };
        }

        if (commanderNames.Count == 0 || string.IsNullOrWhiteSpace(commanderNames[0]))
        {
            return new() { UnavailableReason = "invalid commander slug" };
        }

        string slug = EdhrecCardLookup.Slugify(commanderNames[0]);
        if (!EdhrecCommanderThemeService.IsValidSlug(slug))
        {
            return new() { UnavailableReason = "invalid commander slug" };
        }

        string? fallbackReason = null;
        if (bracketSlug is not null && Array.IndexOf(BracketSlugs, bracketSlug) >= 0)
        {
            var bracketEntries = await FetchAsync($"commanders/{slug}/{bracketSlug}.json", cancellationToken).ConfigureAwait(false);
            if (bracketEntries is { Count: > 0 })
            {
                return new() { Succeeded = true, Page = bracketSlug, Entries = bracketEntries };
            }

            fallbackReason = bracketEntries is null ? "bracket page failed" : "bracket page had no cards";
        }

        var entries = await FetchAsync($"commanders/{slug}.json", cancellationToken).ConfigureAwait(false);
        return entries is null
            ? new() { UnavailableReason = "unfiltered page failed" }
            : new() { Succeeded = true, Page = "unfiltered", Entries = entries, FallbackReason = fallbackReason };
    }

    /// <summary>Releases the source's RestSharp client.</summary>
    public void Dispose() => _client.Dispose();

    private async Task<IReadOnlyList<EdhrecCommanderCardListEntry>?> FetchAsync(string resource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var request = new RestRequest(resource, Method.Get);
            var response = await _pipeline.ExecuteAsync(
                ct => new ValueTask<RestResponse>(_client.ExecuteAsync(request, ct)), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (response.ErrorException is { } error && error is not (HttpRequestException or IOException))
            {
                ExceptionDispatchInfo.Throw(error);
            }

            if (!response.IsSuccessful)
            {
                LogFailure(
                    resource, response.ErrorException?.GetType().Name ?? response.StatusCode.ToString(),
                    response.ErrorException);
                return null;
            }

            if (string.IsNullOrWhiteSpace(response.Content))
            {
                LogFailure(resource, "empty response");
                return null;
            }

            if (response.Content.Length > EdhrecCommanderThemeService.MaxResponseCharacters ||
                response.RawBytes?.Length > HttpClientServiceCollectionExtensions.EdhrecMaxResponseBytes)
            {
                LogFailure(resource, "oversized response");
                return null;
            }

            var entries = ParseEntries(response.Content);
            cancellationToken.ThrowIfCancellationRequested();
            if (entries is null)
            {
                LogFailure(resource, "missing card lists");
            }

            return entries;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutRejectedException
            or OperationCanceledException or JsonException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LogFailure(resource, ex.GetType().Name, ex);
            return null;
        }
    }

    private void LogFailure(string resource, string failureKind, Exception? exception = null) =>
        _logger?.LogDebug(exception, "EDHREC fetch failed for {Resource}: {FailureKind}", resource, failureKind);

    private static IReadOnlyList<EdhrecCommanderCardListEntry>? ParseEntries(string content)
    {
        using var document = JsonDocument.Parse(content);
        var container = Property(document.RootElement, "container");
        var dictionary = Property(container, "json_dict");
        var lists = Property(dictionary, "cardlists");
        if (lists.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var entries = new List<EdhrecCommanderCardListEntry>();
        foreach (var list in lists.EnumerateArray())
        {
            var header = Property(list, "header");
            var cards = Property(list, "cardviews");
            if (header.ValueKind != JsonValueKind.String || cards.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var card in cards.EnumerateArray())
            {
                var name = Property(card, "name");
                string? cardName = name.ValueKind == JsonValueKind.String ? name.GetString() : null;
                if (string.IsNullOrWhiteSpace(cardName))
                {
                    return null;
                }

                var decks = Property(card, "inclusion");
                var potentialDecks = Property(card, "potential_decks");
                var lift = Property(card, "lift");
                var synergy = Property(card, "synergy");
                entries.Add(new()
                {
                    CardName = cardName,
                    ListHeader = header.GetString()!,
                    Decks = decks.ValueKind == JsonValueKind.Number && decks.TryGetInt32(out int count) ? count : null,
                    PotentialDecks = potentialDecks.ValueKind == JsonValueKind.Number && potentialDecks.TryGetInt32(out int potential) ? potential : null,
                    Lift = lift.ValueKind == JsonValueKind.Number ? lift.GetDouble() : null,
                    Synergy = synergy.ValueKind == JsonValueKind.Number ? synergy.GetDouble() : null
                });
            }
        }

        return entries.AsReadOnly();
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
}
