using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Hosting.Http;

/// <summary>
/// DI registration extension for the DeckFlow HTTP-client infrastructure.
/// Extracts the HTTP client wiring from Program.cs
/// so Main stays focused on application-level composition.
/// </summary>
public static class HttpClientServiceCollectionExtensions
{
    // Why: single source of truth for the EDHREC response-size cap; the registration and the
    // card-list source both read it so the buffer limit and the oversize check cannot drift.
    /// <summary>Maximum EDHREC response size, in bytes, buffered by the <c>edhrec</c> client.</summary>
    public const int EdhrecMaxResponseBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Registers all named HttpClients (commander-spellbook, scryfall-rest,
    /// render-api).
    /// </summary>
    /// <remarks>
    /// Call this before <c>AddDeckFlowResiliencePipelines()</c> so the named clients exist when
    /// the Polly pipeline factory wires up its HttpClient-based pipelines.
    /// </remarks>
    /// <param name="services">DI service collection.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddDeckFlowHttpClients(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddHttpClient("render-api", c =>
        {
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            c.Timeout = TimeSpan.FromSeconds(15);
        }).RemoveAllLoggers();

        services.AddHttpClient("edhrec", c =>
        {
            c.BaseAddress = new Uri("https://json.edhrec.com/pages/");
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0");
            c.MaxResponseContentBufferSize = EdhrecMaxResponseBytes;
            c.Timeout = TimeSpan.FromSeconds(15);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            // Why: the singleton RestClient retains its handler; renew connections to refresh DNS.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        });

        services.AddHttpClient(CommanderSpellbookTransport.HttpClientName, CommanderSpellbookTransport.ConfigureHttpClient);

        services.AddHttpClient(ScryfallRestClientFactory.HttpClientName, ScryfallRestClientFactory.ConfigureHttpClient);

        return services;
    }
}
