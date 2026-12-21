using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using Polly;
using Polly.Registry;
using RestSharp;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Uses the shared discovery provider without following Scryfall pagination in a session.</summary>
internal sealed class AgentObservationDiscoveryProvider(
    IScryfallRestClientFactory clientFactory,
    ResiliencePipelineProvider<string> pipelineProvider,
    ICommanderRulesetProvider rulesetProvider) : ICardDiscoveryProvider
{
    public async Task<DiscoverySearchPage> SearchAsync(DiscoveryQuery query, CancellationToken cancellationToken = default)
    {
        using var client = clientFactory.Create();
        var pipeline = pipelineProvider.GetPipeline<RestResponse>("scryfall") ?? ResiliencePipeline<RestResponse>.Empty;
        var truncated = false;
        var provider = new ScryfallCardDiscoveryProvider(clientFactory, pipelineProvider, rulesetProvider, client,
            async (request, token) =>
            {
                var response = await ScryfallThrottle.ExecuteAsync(
                    ScryfallEndpoint.Search,
                    ct => pipeline.ExecuteAsync(
                        async pollyCt => await client.ExecuteAsync<ScryfallSearchResponse>(request, pollyCt).ConfigureAwait(false),
                        ct).AsTask(),
                    token);
                if (response.Data is { HasMore: true } page)
                {
                    // Stop the shared provider from following the link while retaining the truncation signal.
                    truncated = true;
                    response.Data = page with { HasMore = false };
                }

                return response;
            });
        var result = await provider.SearchAsync(query, cancellationToken);
        return result with { Truncated = truncated };
    }
}
