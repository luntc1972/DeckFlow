using System.Net;
using DeckFlow.CLI.CategoryKnowledgeApi;
using Polly;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.CategoryKnowledgeApi;

/// <summary>Verifies redirect handling for category knowledge API requests.</summary>
public sealed class CategoryKnowledgeHttpReaderRedirectTests
{
    /// <summary>Rejects a redirect to another host after the first request.</summary>
    [Theory]
    [InlineData("https://redirect.test/another-route?key=owner-key-canary", "redirect.test")]
    [InlineData("//other.test/another-route?key=owner-key-canary", "other.test")]
    public async Task GetProcessedDeckCountAsync_CrossHostRedirect_ThrowsAfterOneRequest(string location, string host)
    {
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.TryAddWithoutValidation("Location", location);
            return response;
        });
        using var reader = CreateReader(handler);

        var exception = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, exception.Reason);
        Assert.Contains($"base URL redirected to {host}", exception.Message);
        Assert.Contains("Set DECKFLOW_AGENT_API_URL to the final address", exception.Message);
        Assert.DoesNotContain("owner-key-canary", exception.Message);
        Assert.DoesNotContain("/another-route", exception.Message);
        Assert.DoesNotContain("?key=", exception.Message);
        Assert.Single(handler.Requests);
    }

    /// <summary>Reports redirect guidance even when no destination can be parsed.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("https://[invalid-location/owner-key-canary")]
    public async Task GetProcessedDeckCountAsync_RedirectWithoutUsableLocation_ReportsGuidanceWithoutHost(string? location)
    {
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            if (location is not null)
            {
                response.Headers.TryAddWithoutValidation("Location", location);
            }

            return response;
        });
        using var reader = CreateReader(handler);

        var exception = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, exception.Reason);
        Assert.Contains("base URL redirected. Set DECKFLOW_AGENT_API_URL to the final address", exception.Message);
        Assert.DoesNotContain("invalid-location", exception.Message);
        Assert.DoesNotContain("owner-key-canary", exception.Message);
        Assert.Single(handler.Requests);
    }

    /// <summary>Verifies that redirect guidance includes hosts through the DNS length limit.</summary>
    [Theory]
    [InlineData(253, true)]
    [InlineData(254, false)]
    public async Task GetProcessedDeckCountAsync_RedirectHostAtDnsBoundary_ReportsOnlyAllowedHost(int length, bool showHost)
    {
        var label = new string('a', 63);
        var host = $"{label}.{label}.{label}.{new string('b', length - 192)}";
        var location = new Uri($"https://{host}/another-route");
        Assert.Equal(length, location.Host.Length);
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = location;
            return response;
        });
        using var reader = CreateReader(handler);

        var exception = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, exception.Reason);
        var destination = showHost ? $" to {host}" : string.Empty;
        Assert.Contains($"base URL redirected{destination}. Set DECKFLOW_AGENT_API_URL to the final address", exception.Message);
        Assert.Single(handler.Requests);
    }

    /// <summary>Verifies that the normalized hostname cannot disclose a mixed-case key.</summary>
    [Fact]
    public async Task GetProcessedDeckCountAsync_RedirectHostContainsMixedCaseKey_RedactsHostSubstring()
    {
        const string key = "Owner-Key-Canary";
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri($"https://prefix-{key}.test/");
            return response;
        });
        using var reader = CreateReader(handler, key);

        var exception = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, exception.Reason);
        Assert.Contains("prefix-[redacted].test", exception.Message);
        Assert.DoesNotContain(key, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static CategoryKnowledgeHttpReader CreateReader(StubHandler handler, string apiKey = "owner-key-canary")
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        CategoryKnowledgeApiPipeline.Build(builder);
        var pipelines = new TestPipelineProvider((CategoryKnowledgeApiPipeline.Name, builder.Build()));
        var options = new CategoryKnowledgeApiClientOptions
        {
            BaseUrl = new Uri("https://deckflow.test"),
            ApiKey = apiKey
        };
        return new CategoryKnowledgeHttpReader(options, pipelines, new CategoryKnowledgeHealth(), logger: null, handler: handler);
    }
}
