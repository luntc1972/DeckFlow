using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.Integration;

/// <summary>
/// Startup smoke test for the named Polly v8 resilience pipelines. A misspelled or removed
/// pipeline name would otherwise surface only at runtime on the first upstream call
/// (<see cref="KeyNotFoundException"/>); this fails fast at test time instead.
///
/// The provider is built once in a static field and reused for convenience; registration is
/// per-collection (TryAddSingleton) so this is not order-dependent.
/// </summary>
public sealed class ResiliencePipelineFactoryTests
{
    private static readonly ResiliencePipelineProvider<string> Provider = BuildProvider();

    private static ResiliencePipelineProvider<string> BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        return services.BuildServiceProvider()
            .GetRequiredService<ResiliencePipelineProvider<string>>();
    }

    [Theory]
    [InlineData("spellbook")]
    [InlineData("tagger")]
    [InlineData("tagger-post")]
    [InlineData("scryfall")]
    [InlineData("render")]
    [InlineData("moxfield")]
    [InlineData("moxfield-fallback")]
    public void EveryNamedPipeline_Resolves(string name)
    {
        var pipeline = Provider.GetPipeline<RestResponse>(name);
        Assert.NotNull(pipeline);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 3)]
    [InlineData(HttpStatusCode.NotFound, 1)]
    public async Task RenderApiPipeline_RetriesTransientResponsesWithAttemptTimeout(
        HttpStatusCode statusCode, int expectedAttempts)
    {
        var pipeline = Provider.GetPipeline<RestResponse>("render");
        int attempts = 0;

        var response = await pipeline.ExecuteAsync(cancellationToken =>
        {
            Assert.True(cancellationToken.CanBeCanceled);
            attempts++;
            return ValueTask.FromResult(new RestResponse { StatusCode = statusCode });
        });

        Assert.Equal(statusCode, response.StatusCode);
        Assert.Equal(expectedAttempts, attempts);
    }

    [Fact]
    public void RenderApiPipeline_RegisteredOptions_HasConstant200MillisecondDelayAndFiveSecondAttemptTimeout()
    {
        var pipeline = Provider.GetPipeline<RestResponse>("render");

        // Polly 8.7 wraps the registered composite pipeline in an execution-tracking component.
        // Read its strategy options directly so each duration is exact and the test uses no wall-clock waits.
        var tracking = ReadProperty(pipeline, "Component");
        Assert.NotNull(tracking);
        var composite = ReadProperty(tracking, "Component");
        Assert.NotNull(composite);
        var components = Assert.IsAssignableFrom<IEnumerable>(ReadProperty(composite, "Components"));
        var options = components.Cast<object>().Select(component => ReadProperty(component, "Options"));

        Assert.Collection(options,
            option =>
            {
                var retry = Assert.IsType<Polly.Retry.RetryStrategyOptions<RestResponse>>(option);
                Assert.Equal(TimeSpan.FromMilliseconds(200), retry.Delay);
                Assert.Equal(DelayBackoffType.Constant, retry.BackoffType);
                Assert.False(retry.UseJitter);
            },
            option => Assert.Equal(TimeSpan.FromSeconds(5), Assert.IsType<TimeoutStrategyOptions>(option).Timeout));

        static object? ReadProperty(object instance, string name)
            => instance.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(instance);
    }

    [Fact]
    public void RemovedBanListPipeline_DoesNotResolve()
    {
        Assert.Throws<KeyNotFoundException>(() => Provider.GetPipeline<RestResponse>("banlist"));
    }

    [Fact]
    public async Task MoxfieldFallbackPipeline_EveryOption_IsBuiltIntoPipeline()
    {
        var pipeline = BuildProvider().GetPipeline<RestResponse>("moxfield-fallback");
        int attempts = 0;

        var response = await pipeline.ExecuteAsync(cancellationToken =>
        {
            // The timeout must supply a cancellable token even without caller cancellation.
            Assert.True(cancellationToken.CanBeCanceled);
            attempts++;
            return new ValueTask<RestResponse>(new RestResponse
            {
                StatusCode = attempts == 1 ? 0 : HttpStatusCode.OK,
            });
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, attempts);
        Assert.Equal(2, ResiliencePipelineFactory.GetMoxfieldFallbackStrategyOptions().Count);
    }

    [Fact]
    public void MoxfieldFallbackPipeline_RegisteredOptions_Has30SecondTotalTimeoutAndNoCircuitBreaker()
    {
        var strategies = ResiliencePipelineFactory.GetMoxfieldFallbackStrategyOptions();

        Assert.Collection(strategies,
            strategy => Assert.Equal(System.TimeSpan.FromSeconds(30), Assert.IsType<TimeoutStrategyOptions>(strategy).Timeout),
            strategy => Assert.Equal(1, Assert.IsType<Polly.Retry.RetryStrategyOptions<RestResponse>>(strategy).MaxRetryAttempts));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData((HttpStatusCode)429)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData((HttpStatusCode)520)]
    public async Task MoxfieldPipeline_HttpStatus_IsNotRetried(HttpStatusCode statusCode)
    {
        var attempts = 0;
        var pipeline = Provider.GetPipeline<RestResponse>("moxfield");

        _ = await pipeline.ExecuteAsync(_ =>
        {
            attempts++;
            return ValueTask.FromResult(new RestResponse { StatusCode = statusCode });
        });

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task MoxfieldPipeline_StatusZeroTransportFailure_IsRetried()
    {
        var attempts = 0;
        var pipeline = Provider.GetPipeline<RestResponse>("moxfield");

        _ = await pipeline.ExecuteAsync(_ =>
        {
            attempts++;
            return ValueTask.FromResult(new RestResponse { ResponseStatus = ResponseStatus.Error });
        });

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void UnregisteredPipeline_FailsFast()
    {
        // Documents real behavior: an unknown key throws rather than returning a silent no-op,
        // so a typo'd pipeline name surfaces loudly on first use.
        Assert.Throws<KeyNotFoundException>(
            () => Provider.GetPipeline<RestResponse>("does-not-exist"));
    }

    [Fact]
    public void ScryfallBudget_MatchesIndependentProductionContract()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), ResiliencePipelineFactory.ScryfallTotalTimeout);
        Assert.Equal(2, ResiliencePipelineFactory.ScryfallMaxRetryAttempts);
    }

    [Fact]
    public void EdhrecBudget_CoversAllAttemptsWithPerAttemptTimeout()
    {
        const int maxRetryAttempts = 2;

        Assert.True(
            ResiliencePipelineFactory.EdhrecTotalTimeout >=
            (maxRetryAttempts + 1) * ResiliencePipelineFactory.EdhrecAttemptTimeout);
    }

    [Fact]
    public async Task ArchidektPipeline_ArchidektLimiterTrip_IsNotRetried()
    {
        var attempts = 0;
        var pipeline = Provider.GetPipeline<RestResponse>("archidekt");

        await Assert.ThrowsAsync<ArchidektRateLimitedException>(async () => await pipeline.ExecuteAsync(
            _ =>
            {
                attempts++;
                return ValueTask.FromException<RestResponse>(new ArchidektRateLimitedException("trip", null));
            }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task ArchidektPipeline_ArchidektLimiterControl_StillRetriesPlainHttpRequestException()
    {
        var attempts = 0;
        var pipeline = Provider.GetPipeline<RestResponse>("archidekt");

        await Assert.ThrowsAsync<HttpRequestException>(async () => await pipeline.ExecuteAsync(
            _ =>
            {
                attempts++;
                return ValueTask.FromException<RestResponse>(new HttpRequestException("transient"));
            }));

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task ScryfallTimeout_UsesTotalBudgetAcrossRetries()
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        ResiliencePipelineFactory.BuildScryfall(builder, TimeSpan.FromMilliseconds(200));
        var pipeline = builder.Build();

        await Assert.ThrowsAsync<TimeoutRejectedException>(
            async () => await pipeline.ExecuteAsync(
                async cancellationToken =>
                {
                    await Task.Delay(150, cancellationToken);
                    return new RestResponse { StatusCode = HttpStatusCode.InternalServerError };
                }));
    }

    [Fact]
    public async Task EdhrecTimeout_SlowAttempt_RetriesAndReturnsLaterSuccess()
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        ResiliencePipelineFactory.BuildEdhrec(
            builder,
            // Why: The total budget is not under test; a tight wall-clock budget flaked on loaded CI runners.
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(10));
        var pipeline = builder.Build();
        int attempts = 0;

        RestResponse response = await pipeline.ExecuteAsync(
            async cancellationToken =>
            {
                attempts++;
                if (attempts == 1)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }

                return new RestResponse { StatusCode = HttpStatusCode.OK };
            });

        Assert.Equal(2, attempts);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void AddDeckFlowResiliencePipelines_SeparateContainers_ShareProviderAndPipeline()
    {
        using var first = new ServiceCollection().AddDeckFlowResiliencePipelines().BuildServiceProvider();
        using var second = new ServiceCollection().AddDeckFlowResiliencePipelines().BuildServiceProvider();

        var firstProvider = first.GetRequiredService<ResiliencePipelineProvider<string>>();
        var secondProvider = second.GetRequiredService<ResiliencePipelineProvider<string>>();

        Assert.Same(firstProvider, secondProvider);
        Assert.Same(
            firstProvider.GetPipeline<RestResponse>("scryfall"),
            secondProvider.GetPipeline<RestResponse>("scryfall"));
    }
}
