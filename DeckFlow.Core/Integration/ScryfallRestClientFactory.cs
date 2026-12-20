using RestSharp;

namespace DeckFlow.Core.Integration;

/// <summary>
/// DI-friendly Scryfall REST client factory backed by a host-supplied <see cref="HttpClient"/> source.
/// BaseAddress + UserAgent + Accept headers come from <see cref="ConfigureHttpClient"/>, which the
/// host applies to the named <see cref="HttpClientName"/> registration (D-01). Recreating the
/// RestClient per call is the canonical pattern when the host owns the underlying handler
/// lifecycle — RestClient is a lightweight wrapper around HttpClient and the host rotates handlers
/// every 5 minutes.
/// </summary>
public sealed class ScryfallRestClientFactory : IScryfallRestClientFactory
{
    /// <summary>Name of the <see cref="HttpClient"/> registration the host must provide.</summary>
    public const string HttpClientName = "scryfall-rest";

    private readonly Func<HttpClient> _createHttpClient;

    /// <summary>Creates a new factory that obtains a client from <paramref name="createHttpClient"/> on every <see cref="Create"/>.</summary>
    public ScryfallRestClientFactory(Func<HttpClient> createHttpClient)
    {
        ArgumentNullException.ThrowIfNull(createHttpClient);
        _createHttpClient = createHttpClient;
    }

    /// <summary>Applies the base address, user agent and accept header the Scryfall client requires.</summary>
    /// <param name="client">The client to configure.</param>
    public static void ConfigureHttpClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.BaseAddress = new Uri("https://api.scryfall.com/");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0 (+https://github.com/luntc1972/DeckFlow)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json;q=0.9,*/*;q=0.8");
    }

    /// <inheritdoc />
    public RestClient Create()
    {
        var httpClient = _createHttpClient();
        return new RestClient(httpClient);
    }
}
