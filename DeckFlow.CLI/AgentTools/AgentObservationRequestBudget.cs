using System.Collections.Concurrent;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using Microsoft.Extensions.Http;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Counts outbound attempts across the existing transports for one reserved observation.</summary>
internal sealed class AgentObservationRequestBudget(Func<HttpMessageHandler>? transportHandlerFactory = null)
    : IHttpMessageHandlerBuilderFilter
{
    private readonly ConcurrentDictionary<AgentProvider, string> _providerEndpoints = new();
    private readonly ConcurrentDictionary<string, byte> _auxiliaryHosts = new(StringComparer.Ordinal);
    private int _attempts;

    internal IEnumerable<KeyValuePair<AgentProvider, string>> ProviderEndpoints => _providerEndpoints;
    internal IEnumerable<string> AuxiliaryHosts => _auxiliaryHosts.Keys;

    internal bool Exceeded => Volatile.Read(ref _attempts) > AgentCostTable.MaxNestedRequests;

    /// <inheritdoc />
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (transportHandlerFactory is not null)
        {
            builder.PrimaryHandler.Dispose();
            builder.PrimaryHandler = transportHandlerFactory();
        }
        else if (builder.PrimaryHandler is SocketsHttpHandler sockets)
        {
            sockets.AllowAutoRedirect = false;
        }
        else if (builder.PrimaryHandler is HttpClientHandler client)
        {
            client.AllowAutoRedirect = false;
        }

        var provider = builder.Name switch
        {
            "scryfall-rest" => AgentProvider.Scryfall,
            "commander-spellbook" => AgentProvider.Spellbook,
            _ => (AgentProvider?)null,
        };
        var auxiliary = builder.Name is "commander-banlist" or AgentObservationSession.WizardsRulesClient;
        builder.AdditionalHandlers.Add(new CountingHandler(this, provider, auxiliary));
    };

    internal HttpMessageHandler CreateCategoryHandler() => new CountingHandler(this, AgentProvider.ProductionCategories)
    {
        InnerHandler = transportHandlerFactory?.Invoke() ?? new HttpClientHandler { AllowAutoRedirect = false },
    };

    private sealed class CountingHandler(AgentObservationRequestBudget budget, AgentProvider? provider, bool auxiliary = false)
        : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AgentCostTable.Observation(Interlocked.Increment(ref budget._attempts)).Error is not null)
            {
                throw new HttpRequestException("Observation request cap exceeded.");
            }

            if (request.RequestUri is { IsAbsoluteUri: true } uri)
            {
                if (provider is { } source)
                {
                    budget._providerEndpoints.TryAdd(source, uri.GetLeftPart(UriPartial.Authority));
                }
                else if (auxiliary)
                {
                    budget._auxiliaryHosts.TryAdd(uri.Host, 0);
                }
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
