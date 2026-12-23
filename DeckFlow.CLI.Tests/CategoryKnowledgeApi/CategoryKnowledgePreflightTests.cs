using System.Net;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Registry;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

public sealed class CategoryKnowledgePreflightTests
{
    private const string ApiKey = "preflight-test-key-91ab";

    [Fact]
    public async Task Preflight_SlowFirstResponse_Succeeds()
    {
        // Why: a Render cold start answers slower than the reader's whole budget; preflight must outlast it.
        var delay = CategoryKnowledgeApiPipeline.TotalTimeout + TimeSpan.FromSeconds(1);
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(delay, ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new CountResponse(1234), new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json"),
            };
        });
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health).RunAsync();

        Assert.True(result.Ok, result.Message);
        Assert.Null(result.Reason);
        Assert.Single(handler.Requests);
        Assert.False(health.HasFailed);
    }

    [Fact]
    public async Task Preflight_404_ReportsKeyRejectedOrDark()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health).RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.KeyRejectedOrDark, result.Reason);
        Assert.Contains("DECKFLOW_AGENT_API_KEY", result.Message);
        Assert.DoesNotContain(ApiKey, result.Message);
        Assert.Equal("/" + CategoryKnowledgeApiRoutes.Prefix + "/" + CategoryKnowledgeApiRoutes.ProcessedDeckCount, Assert.Single(handler.Requests).Path);
        Assert.Equal(ApiKey, handler.Requests[0].AgentKey);
        Assert.True(health.HasFailed);
    }

    /// <summary>Reports where the configured endpoint redirected and how to configure the final endpoint.</summary>
    [Fact]
    public async Task Preflight_Redirect_ReportsFinalAddressGuidance()
    {
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            response.Headers.Location = new Uri($"https://redirect.test/category-route?key={ApiKey}");
            return response;
        });
        var health = new CategoryKnowledgeHealth();
        using var preflight = CreatePreflight(handler, health);

        var result = await preflight.RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, result.Reason);
        Assert.Contains("base URL redirected to redirect.test", result.Message);
        Assert.Contains("Set DECKFLOW_AGENT_API_URL to the final address", result.Message);
        Assert.DoesNotContain("/category-route", result.Message);
        Assert.DoesNotContain(ApiKey, result.Message);
        Assert.Single(handler.Requests);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Preflight_Unreachable_ReportsUnreachable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health).RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.Unreachable, result.Reason);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Preflight_500_ReportsServerErrorWithoutRetry()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health).RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.ServerError, result.Reason);
        Assert.Single(handler.Requests);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Preflight_NeverResponds_ReportsTimeout()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health, TimeSpan.FromMilliseconds(200)).RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.Timeout, result.Reason);
        Assert.Single(handler.Requests);
        Assert.True(health.HasFailed);
    }

    [Fact]
    public async Task Preflight_CallerCancelled_RecordsFailureAndRethrows()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var health = new CategoryKnowledgeHealth();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreatePreflight(handler, health).RunAsync(cts.Token));

        Assert.True(health.HasFailed);
    }

    [Theory]
    [InlineData("<html>not json</html>")]
    [InlineData("{}")]
    public async Task Preflight_UnusableBody_ReportsBadResponse(string body)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
        var health = new CategoryKnowledgeHealth();

        var result = await CreatePreflight(handler, health).RunAsync();

        Assert.False(result.Ok);
        Assert.Equal(CategoryKnowledgeUnavailableReason.BadResponse, result.Reason);
        Assert.True(health.HasFailed);
    }

    private static CategoryKnowledgePreflight CreatePreflight(StubHandler handler, ICategoryKnowledgeHealth health, TimeSpan timeout)
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        CategoryKnowledgeApiPipeline.BuildPreflight(builder, timeout);
        var options = new CategoryKnowledgeApiClientOptions { BaseUrl = new Uri("http://deckflow.test"), ApiKey = ApiKey };
        return new CategoryKnowledgePreflight(
            options,
            new TestPipelineProvider((CategoryKnowledgeApiPipeline.PreflightName, builder.Build())),
            health,
            logger: null,
            handler);
    }

    private static CategoryKnowledgePreflight CreatePreflight(StubHandler handler, ICategoryKnowledgeHealth health)
    {
        // Why: the real registered preflight pipeline, so the 90 s budget and no-retry policy are what is tested.
        var pipelines = new ServiceCollection()
            .AddCategoryKnowledgeApiPipeline()
            .BuildServiceProvider()
            .GetRequiredService<ResiliencePipelineProvider<string>>();
        var options = new CategoryKnowledgeApiClientOptions { BaseUrl = new Uri("http://deckflow.test"), ApiKey = ApiKey };
        return new CategoryKnowledgePreflight(options, pipelines, health, logger: null, handler);
    }
}
