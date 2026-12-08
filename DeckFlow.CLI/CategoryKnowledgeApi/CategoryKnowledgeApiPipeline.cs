using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;
using Polly.Timeout;
using RestSharp;

namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Registers the Polly pipeline the CLI uses to call the site's category knowledge API.
/// </summary>
public static class CategoryKnowledgeApiPipeline
{
    /// <summary>Pipeline name resolved by <see cref="CategoryKnowledgeHttpReader"/>.</summary>
    public const string Name = "category-knowledge-api";

    /// <summary>Pipeline name resolved by <see cref="CategoryKnowledgePreflight"/>.</summary>
    public const string PreflightName = "category-knowledge-api-preflight";

    internal const int MaxRetryAttempts = 2;
    internal static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(6);
    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(200);

    // Why: a Render cold start can take 30-60 s; the preflight waits it out once instead of failing the run.
    internal static readonly TimeSpan PreflightTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Adds the <c>category-knowledge-api</c> and <c>category-knowledge-api-preflight</c> pipelines to DeckFlow's
    /// shared pipeline registry.
    /// </summary>
    /// <param name="services">CLI service collection.</param>
    public static IServiceCollection AddCategoryKnowledgeApiPipeline(this IServiceCollection services)
    {
        // Why: the shared Web registry, not a second provider, so this coexists with AddDeckFlowResiliencePipelines
        // in one container.
        services.AddResiliencePipeline<string, RestResponse>(Name, static builder => Build(builder));
        services.AddResiliencePipeline<string, RestResponse>(PreflightName, static builder => BuildPreflight(builder));
        return services;
    }

    /// <summary>
    /// Total timeout around retries around a per-attempt timeout. No retry on 400 or 404.
    /// </summary>
    internal static void Build(
        ResiliencePipelineBuilder<RestResponse> builder,
        TimeSpan? totalTimeout = null,
        TimeSpan? attemptTimeout = null,
        TimeSpan? retryDelay = null) => builder
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = totalTimeout ?? TotalTimeout,
                Name = Name + "-total",
            })
            .AddRetry(new RetryStrategyOptions<RestResponse>
            {
                MaxRetryAttempts = MaxRetryAttempts,
                Delay = retryDelay ?? RetryBaseDelay,
                BackoffType = DelayBackoffType.Exponential,
                ShouldHandle = new PredicateBuilder<RestResponse>()
                    .HandleResult(static response => IsTransient(response))
                    .Handle<HttpRequestException>()
                    .Handle<TimeoutRejectedException>(),
                DelayGenerator = static args => new ValueTask<TimeSpan?>(RetryAfter(args.Outcome.Result)),
            })
            .AddTimeout(attemptTimeout ?? AttemptTimeout);

    // Why: RestSharp sets ResponseStatus.Error for HTTP error statuses too; status 0 means no response arrived.
    /// <summary>
    /// One attempt with a long total timeout and no retry.
    /// </summary>
    internal static void BuildPreflight(ResiliencePipelineBuilder<RestResponse> builder, TimeSpan? timeout = null) => builder
        .AddTimeout(new TimeoutStrategyOptions
        {
            Timeout = timeout ?? PreflightTimeout,
            Name = PreflightName,
        });

    private static bool IsTransient(RestResponse response)
        => response.StatusCode == 0
            || response.StatusCode == HttpStatusCode.RequestTimeout
            || response.StatusCode == HttpStatusCode.TooManyRequests
            || (int)response.StatusCode >= 500;

    // Why: honour a 429's Retry-After (seconds or HTTP date); null falls back to exponential backoff.
    private static TimeSpan? RetryAfter(RestResponse? response)
    {
        if (response?.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return null;
        }

        var value = response.Headers?
            .FirstOrDefault(header => string.Equals(header.Name, "Retry-After", StringComparison.OrdinalIgnoreCase))?
            .Value?
            .ToString();
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var retryAt))
        {
            var wait = retryAt - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }
}
