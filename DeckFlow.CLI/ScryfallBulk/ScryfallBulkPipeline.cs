using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.CLI.ScryfallBulk;

/// <summary>Registers the HTTP client and resilience pipeline for bulk downloads.</summary>
public static class ScryfallBulkPipeline
{
    /// <summary>The shared registry key and named HTTP client.</summary>
    public const string Name = "scryfall-bulk";

    /// <summary>Registers bulk transport with a ten-minute total timeout.</summary>
    public static IServiceCollection AddScryfallBulkPipeline(this IServiceCollection services)
    {
        services.AddHttpClient(Name, client =>
        {
            client.BaseAddress = new Uri("https://api.scryfall.com/");
            client.Timeout = TimeSpan.FromMinutes(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DeckFlow/1.0 (+https://github.com/luntc1972/DeckFlow)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json;q=0.9,*/*;q=0.8");
        });
        services.AddResiliencePipeline<string, RestResponse>(Name, builder => builder
            .AddTimeout(TimeSpan.FromMinutes(10))
            .AddRetry(new RetryStrategyOptions<RestResponse>
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromSeconds(1),
                BackoffType = DelayBackoffType.Exponential,
                ShouldHandle = new PredicateBuilder<RestResponse>()
                    .HandleResult(response => response.StatusCode == 0 || (int)response.StatusCode >= 500)
                    .Handle<HttpRequestException>(exception => exception.StatusCode is null || (int)exception.StatusCode >= 500)
                    .Handle<TimeoutRejectedException>(),
            }));
        return services;
    }
}
