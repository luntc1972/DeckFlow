using DeckFlow.Core.Agent;
using Microsoft.Extensions.Http;

namespace DeckFlow.CLI.AgentTools;

/// <summary>Counts outbound attempts across the existing transports for one reserved observation.</summary>
internal sealed class AgentObservationRequestBudget : IHttpMessageHandlerBuilderFilter
{
    private int _attempts;

    internal bool Exceeded => Volatile.Read(ref _attempts) > AgentCostTable.MaxNestedRequests;

    /// <inheritdoc />
    public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
    {
        next(builder);
        if (builder.PrimaryHandler is SocketsHttpHandler sockets)
        {
            sockets.AllowAutoRedirect = false;
        }
        else if (builder.PrimaryHandler is HttpClientHandler client)
        {
            client.AllowAutoRedirect = false;
        }

        builder.AdditionalHandlers.Add(new CountingHandler(this));
    };

    internal HttpMessageHandler CreateCategoryHandler() => new CountingHandler(this)
    {
        InnerHandler = new HttpClientHandler { AllowAutoRedirect = false },
    };

    private sealed class CountingHandler(AgentObservationRequestBudget budget) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (AgentCostTable.Observation(Interlocked.Increment(ref budget._attempts)).Error is not null)
            {
                throw new HttpRequestException("Observation request cap exceeded.");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
