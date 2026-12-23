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
    [Fact]
    public async Task GetProcessedDeckCountAsync_CrossHostRedirect_ThrowsAfterOneRequest()
    {
        using var handler = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://redirect.test/another-route?key=owner-key-canary");
            return response;
        });
        using var reader = CreateReader(handler);

        var exception = await Assert.ThrowsAsync<CategoryKnowledgeUnavailableException>(
            () => reader.GetProcessedDeckCountAsync());

        Assert.Equal(CategoryKnowledgeUnavailableReason.Redirected, exception.Reason);
        Assert.Contains("base URL redirected to redirect.test", exception.Message);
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

    private static CategoryKnowledgeHttpReader CreateReader(StubHandler handler)
    {
        var builder = new ResiliencePipelineBuilder<RestResponse>();
        CategoryKnowledgeApiPipeline.Build(builder);
        var pipelines = new TestPipelineProvider((CategoryKnowledgeApiPipeline.Name, builder.Build()));
        var options = new CategoryKnowledgeApiClientOptions
        {
            BaseUrl = new Uri("https://deckflow.test"),
            ApiKey = "owner-key-canary"
        };
        return new CategoryKnowledgeHttpReader(options, pipelines, new CategoryKnowledgeHealth(), logger: null, handler: handler);
    }
}
