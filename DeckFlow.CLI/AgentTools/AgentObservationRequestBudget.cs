using System.Collections.Concurrent;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.Http;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Counts outbound attempts across the existing transports for one reserved observation.</summary>
internal sealed class AgentObservationRequestBudget(Func<HttpMessageHandler>? transportHandlerFactory = null,
    int maxNestedRequests = AgentCostTable.MaxNestedRequests)
    : IHttpMessageHandlerBuilderFilter
{
    private readonly ConcurrentDictionary<AgentProvider, string> _providerEndpoints = new();
    private readonly ConcurrentDictionary<string, byte> _auxiliaryHosts = new(StringComparer.Ordinal);
    private readonly int _maxNestedRequests = maxNestedRequests;
    private int _attempts;
    private int _blockedRequest;

    internal const string BlockedRequestReason = "Observation blocked a request to an unapproved provider or static host.";

    internal IEnumerable<KeyValuePair<AgentProvider, string>> ProviderEndpoints => _providerEndpoints;
    internal IEnumerable<string> AuxiliaryHosts => _auxiliaryHosts.Keys;

    internal bool Exceeded => Volatile.Read(ref _attempts) > _maxNestedRequests;
    internal bool BlockedRequest => Volatile.Read(ref _blockedRequest) != 0;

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
            ScryfallRestClientFactory.HttpClientName => AgentProvider.Scryfall,
            CommanderSpellbookTransport.HttpClientName => AgentProvider.Spellbook,
            "edhrec" => AgentProvider.Edhrec,
            _ => (AgentProvider?)null,
        };
        builder.AdditionalHandlers.Add(new CountingHandler(this, provider, builder.Name));
    };

    internal HttpMessageHandler CreateCategoryHandler() => new CountingHandler(this, AgentProvider.ProductionCategories)
    {
        InnerHandler = transportHandlerFactory?.Invoke() ?? new HttpClientHandler { AllowAutoRedirect = false },
    };

    private sealed class CountingHandler(AgentObservationRequestBudget budget, AgentProvider? provider, string? clientName = null)
        : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attempts = Interlocked.Increment(ref budget._attempts);
            if (request.RequestUri is not { IsAbsoluteUri: true } uri || !IsApprovedHost(uri.Host))
            {
                Interlocked.Exchange(ref budget._blockedRequest, 1);
                throw new HttpRequestException(BlockedRequestReason);
            }

            if (attempts < 0 || attempts > budget._maxNestedRequests)
            {
                throw new HttpRequestException("Observation request cap exceeded.");
            }

            if (provider is { } source)
            {
                budget._providerEndpoints.TryAdd(source, uri.GetLeftPart(UriPartial.Authority));
            }
            else
            {
                budget._auxiliaryHosts.TryAdd(uri.Host, 0);
            }

            return base.SendAsync(request, cancellationToken);
        }

        private bool IsApprovedHost(string host) => clientName switch
        {
            null => provider == AgentProvider.ProductionCategories,
            ScryfallRestClientFactory.HttpClientName => host == "api.scryfall.com",
            CommanderSpellbookTransport.HttpClientName => host == "backend.commanderspellbook.com",
            "edhrec" => host == "json.edhrec.com",
            "commander-banlist" => host == "mtgcommander.net",
            AgentObservationSession.WizardsRulesClient => host is "magic.wizards.com" or "media.wizards.com",
            _ => false,
        };
    }
}
