using System.Net;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Services;

namespace DeckFlow.CLI.Agent;

/// <summary>Supplies a Scryfall Tagger transport that returns service unavailable locally.</summary>
internal sealed class AgentObservationTaggerTransport(Action<string> onSuppressed) : IScryfallTaggerHttpClient, IDisposable
{
    /// <inheritdoc />
    public HttpClient Inner { get; } = new(new UnavailableHandler(onSuppressed))
    {
        BaseAddress = new Uri("https://tagger.scryfall.com/"),
    };

    /// <inheritdoc />
    public CookieContainer Cookies { get; } = new();

    /// <inheritdoc />
    public void Dispose() => Inner.Dispose();

    private sealed class UnavailableHandler(Action<string> onSuppressed) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onSuppressed("Scryfall Tagger data was suppressed.");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
