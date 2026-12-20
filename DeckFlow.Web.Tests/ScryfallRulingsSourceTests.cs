using System.Net;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests the structured Scryfall rulings source through its request delegate.</summary>
public sealed class ScryfallRulingsSourceTests
{
    private const string ScryfallId = "59a918b1-49f1-4301-bcb4-97cb059a04a2";

    /// <summary>Retrieves structured rulings for the supplied canonical card ID.</summary>
    [Fact]
    public async Task GetRulings_ById_UsesThrottledRulingsEndpoint()
    {
        using var handler = new StubHttpMessageHandler();
        using var cancellation = new CancellationTokenSource();
        RestRequest? sentRequest = null;
        CancellationToken sentToken = default;
        var ruling = new ScryfallRuling("2020-07-01", "wotc", "This ability triggers only once each turn.");
        var source = CreateSource(handler, (request, token) =>
        {
            sentRequest = request;
            sentToken = token;
            return SuccessfulResponseAsync(request, [ruling]);
        });

        var result = await source.GetRulingsAsync(ScryfallId, cancellation.Token);

        Assert.NotNull(sentRequest);
        Assert.Equal($"cards/{ScryfallId}/rulings", sentRequest.Resource);
        Assert.Equal(Method.Get, sentRequest.Method);
        Assert.Equal(cancellation.Token, sentToken);
        Assert.True(result.IsAvailable);
        Assert.Equal(ruling, Assert.Single(result.Rulings));
        Assert.Equal(0, handler.CallCount);
    }

    /// <summary>Reuses a successful empty result for the same card across calls.</summary>
    [Fact]
    public async Task GetRulings_Cached_NoSecondRequest()
    {
        using var handler = new StubHttpMessageHandler();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var requests = 0;
        var source = CreateSource(handler, (request, _) =>
        {
            requests++;
            return SuccessfulResponseAsync(request, []);
        }, cache);

        var first = await source.GetRulingsAsync(ScryfallId);
        var second = await source.GetRulingsAsync(ScryfallId.ToUpperInvariant());

        Assert.True(first.IsAvailable);
        Assert.Empty(first.Rulings);
        Assert.True(second.IsAvailable);
        Assert.Empty(second.Rulings);
        Assert.Equal(1, requests);
        Assert.Equal(0, handler.CallCount);
    }

    private static IScryfallRulingsSource CreateSource(
        StubHttpMessageHandler handler,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallRulingsResponse>>> executeRulingsAsync,
        IMemoryCache? cache = null)
    {
        var httpClientFactory = new FakeHttpClientFactory(new()
        {
            ["scryfall-rest"] = handler
        });
        var clientFactory = new ScryfallRestClientFactory(
            () => httpClientFactory.CreateClient(ScryfallRestClientFactory.HttpClientName));
        return new ScryfallCardLookupService(
            clientFactory,
            new FakeResiliencePipelineProvider(),
            executeRulingsAsyncOverride: executeRulingsAsync,
            rulingsCache: cache);
    }

    private static Task<RestResponse<ScryfallRulingsResponse>> SuccessfulResponseAsync(RestRequest request, List<ScryfallRuling> rulings)
    {
        return Task.FromResult(new RestResponse<ScryfallRulingsResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            IsSuccessStatusCode = true,
            ResponseStatus = ResponseStatus.Completed,
            Data = new ScryfallRulingsResponse(rulings)
        });
    }
}
