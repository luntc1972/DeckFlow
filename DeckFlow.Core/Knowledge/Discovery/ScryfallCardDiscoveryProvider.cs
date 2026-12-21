using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.Core.Knowledge.Discovery;

/// <summary>Fetches EDHREC-ordered card candidates from Scryfall within a fixed page budget.</summary>
public sealed class ScryfallCardDiscoveryProvider : ICardDiscoveryProvider
{
    private readonly ICommanderRulesetProvider _rulesetProvider;
    private readonly Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>> _executeAsync;

    /// <summary>Creates a provider that searches Scryfall through the named <c>scryfall</c> resilience pipeline and the shared throttle.</summary>
    /// <param name="scryfallRestClientFactory">Creates the Scryfall REST client.</param>
    /// <param name="pipelineProvider">Resolves the <c>scryfall</c> resilience pipeline.</param>
    /// <param name="rulesetProvider">Supplies the ban ruleset applied to queries.</param>
    /// <param name="restClientOverride">Optional client replacing the factory-created one.</param>
    /// <param name="executeAsyncOverride">Optional executor replacing the throttled pipeline call.</param>
    public ScryfallCardDiscoveryProvider(
        IScryfallRestClientFactory scryfallRestClientFactory,
        ResiliencePipelineProvider<string> pipelineProvider,
        ICommanderRulesetProvider rulesetProvider,
        RestClient? restClientOverride = null,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>>? executeAsyncOverride = null)
    {
        ArgumentNullException.ThrowIfNull(scryfallRestClientFactory);
        ArgumentNullException.ThrowIfNull(pipelineProvider);
        ArgumentNullException.ThrowIfNull(rulesetProvider);
        _rulesetProvider = rulesetProvider;
        var pipeline = pipelineProvider.GetPipeline<RestResponse>("scryfall") ?? ResiliencePipeline<RestResponse>.Empty;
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
    public async Task<DiscoverySearchPage> SearchAsync(DiscoveryQuery query, CancellationToken cancellationToken = default)
    {
        string scryfallQuery = DiscoveryQueryBuilder.Build(query, _rulesetProvider.Ruleset.BanRuleset);
        var request = new RestRequest("cards/search", Method.Get);
        request.AddQueryParameter("q", scryfallQuery);
        request.AddQueryParameter("order", "edhrec");
        request.AddQueryParameter("unique", "cards");
        request.AddQueryParameter("include_extras", "false");
        request.AddQueryParameter("include_multilingual", "false");

        var cards = new List<ScryfallCard>();
        for (var page = 0; page < DiscoveryLimits.MaxPages; page++)
        {
            var response = await _executeAsync(request, cancellationToken);
            if (page == 0 && (int)response.StatusCode == 404)
            {
                return new DiscoverySearchPage([], false, scryfallQuery);
            }

            if ((int)response.StatusCode == 0)
            {
                throw new DiscoverySearchException(
                    response.ErrorException?.Message ?? response.ErrorMessage ?? "Scryfall search transport failure.",
                    response.ErrorException,
                    null);
            }

            if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
            {
                throw new DiscoverySearchException(
                    $"Scryfall search returned HTTP {(int)response.StatusCode}.",
                    response.ErrorException,
                    response.StatusCode);
            }

            if (response.Data?.Data is null)
            {
                throw new DiscoverySearchException("Scryfall search returned no data.", response.ErrorException, null);
            }

            cards.AddRange(response.Data.Data);
            if (!response.Data.HasMore)
            {
                return new DiscoverySearchPage(cards, false, scryfallQuery);
            }

            if (page + 1 == DiscoveryLimits.MaxPages)
            {
                return new DiscoverySearchPage(cards, true, scryfallQuery);
            }

            if (string.IsNullOrWhiteSpace(response.Data.NextPage))
            {
                throw new InvalidOperationException("Scryfall search returned no next page.");
            }

            request = new RestRequest(response.Data.NextPage, Method.Get);
        }

        return new DiscoverySearchPage(cards, false, scryfallQuery);
    }
}
