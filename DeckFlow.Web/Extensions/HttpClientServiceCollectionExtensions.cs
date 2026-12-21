using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Web.Extensions;

/// <summary>
/// DI registration extension for the DeckFlow HTTP-client infrastructure.
/// Extracts the HTTP client wiring from Program.cs
/// so Main stays focused on application-level composition.
/// </summary>
public static class HttpClientServiceCollectionExtensions
{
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
            c.MaxResponseContentBufferSize = EdhrecCommanderThemeService.MaxResponseBytes;
            c.Timeout = TimeSpan.FromSeconds(15);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            // Why: the singleton RestClient retains its handler; renew connections to refresh DNS.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        });

        services.AddHttpClient("commander-spellbook", c =>
        {
            c.BaseAddress = new Uri("https://backend.commanderspellbook.com/");
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0");
        });

        services.AddHttpClient("scryfall-rest", c =>
        {
            c.BaseAddress = new Uri("https://api.scryfall.com/");
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0 (+https://github.com/luntc1972/DeckFlow)");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json;q=0.9,*/*;q=0.8");
        });

        return services;
    }
}
