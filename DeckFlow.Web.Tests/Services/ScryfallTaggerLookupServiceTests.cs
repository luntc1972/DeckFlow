using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Polly.Registry;
using RichardSzalay.MockHttp;
using System.Net;
using System.Net.Http;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Tests for <see cref="ScryfallTaggerLookupService"/> covering tag fetching, CSRF session handling, kill-switch enforcement, and Scryfall card resolution.
/// </summary>
public sealed class ScryfallTaggerLookupServiceTests
{
    // Scryfall REST response for cards/named?exact=Thrasios, Triton Hero
    private const string ScryfallCardJson = """
{"object":"card","id":"abc123","name":"Thrasios, Triton Hero","set":"lea","collector_number":"161"}
""";

    // Tagger CSRF page HTML — must include Set-Cookie header AND meta csrf-token (LANDMINE 6)
    private const string TaggerCsrfHtml = """
<html><head><meta name="csrf-token" content="test-csrf-token"/></head><body></body></html>
""";

    // Tagger GraphQL response — type must be ORACLE_CARD_TAG (not ORACLE_CARD_THEME) per ScryfallTaggerParsers
    private const string TaggerGraphQlJson = """
{"data":{"card":{"taggings":[{"tag":{"name":"ramp","type":"ORACLE_CARD_TAG","slug":"ramp","weight":1,"status":"APPROVED"}}]}}}
""";

    private static ScryfallTaggerLookupService CreateService(
        MockHttpMessageHandler scryfallMock,
        MockHttpMessageHandler taggerMock,
        ITaggerSessionCache? sessionCache = null,
        ResiliencePipelineProvider<string>? pipelineProvider = null)
    {
        var scryfallHttpClient = scryfallMock.ToHttpClient();
        scryfallHttpClient.BaseAddress = new Uri("https://api.scryfall.com/");
        var restClientFactory = new FakeScryfallRestClientFactory(scryfallHttpClient);

        var taggerHttpClient = taggerMock.ToHttpClient();
        taggerHttpClient.BaseAddress = new Uri("https://tagger.scryfall.com/");
        var typedTaggerClient = new ScryfallTaggerHttpClient(taggerHttpClient);

        var cache = sessionCache
            ?? new TaggerSessionCache(new MemoryCache(new MemoryCacheOptions()));

        return new ScryfallTaggerLookupService(
            restClientFactory,
            typedTaggerClient,
            cache,
            pipelineProvider ?? new FakeResiliencePipelineProvider(),
            new FakeFeatureFlagCache());
    }

    [Fact]
    public async Task LookupOracleTagsAsync_ColdFlow_ReturnsTagsFromGraphQL()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var scryfallRoute = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        var csrfRoute = taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_ga=test-cookie; Path=/; HttpOnly");
                return r;
            });

        var graphqlRoute = taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        var sut = CreateService(scryfallMock, taggerMock);

        var tags = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.NotNull(tags);
        Assert.NotEmpty(tags);
        Assert.Contains("Ramp", tags);  // NormalizeTagName capitalizes first letter

        // All 3 legs fired exactly once
        Assert.Equal(1, scryfallMock.GetMatchCount(scryfallRoute));
        Assert.Equal(1, taggerMock.GetMatchCount(csrfRoute));
        Assert.Equal(1, taggerMock.GetMatchCount(graphqlRoute));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_ColdFlow_AdvancesTaggerThrottleForBothRequests()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();
        var beforePage = DateTime.MinValue;
        var beforePost = DateTime.MinValue;

        scryfallMock.When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);
        taggerMock.When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                beforePage = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Tagger);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html"),
                };
            });
        taggerMock.When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(_ =>
            {
                beforePost = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Tagger);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(TaggerGraphQlJson, System.Text.Encoding.UTF8, "application/json"),
                };
            });

        var sut = CreateService(scryfallMock, taggerMock);

        var tags = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.Contains("Ramp", tags!);
        Assert.True(beforePost > beforePage, "The tagger page GET must advance the throttle gate.");
        Assert.True(ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Tagger) > beforePost,
            "The tagger GraphQL POST must advance the throttle gate.");
    }

    [Fact]
    public async Task LookupOracleTagsAsync_WarmCache_SkipsCsrfAndRestLegs_RefetchesGraphQL()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var scryfallRoute = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        var csrfRoute = taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_ga=test-cookie; Path=/; HttpOnly");
                return r;
            });

        var graphqlRoute = taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        var sut = CreateService(scryfallMock, taggerMock);

        // Cold call
        var first = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);
        // Warm call — the printing and session are cached; GraphQL still reflects current community tags.
        var second = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);

        // Scryfall REST: called once (resolves set+number, which is per-call — not cached in service)
        // CSRF: called once (session cached after cold leg)
        // GraphQL: called twice (one per LookupOracleTagsAsync invocation)
        Assert.Equal(1, taggerMock.GetMatchCount(csrfRoute));
        Assert.Equal(2, taggerMock.GetMatchCount(graphqlRoute));
        // Scryfall REST resolves card on every call (no card-resolution cache in service)
        Assert.Equal(1, scryfallMock.GetMatchCount(scryfallRoute));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_FailedPrintingResolution_IsRetried()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var route = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.TooManyRequests);

        var sut = CreateService(scryfallMock, taggerMock);

        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);
        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        // Why: a 429 without Retry-After is not retried inside ScryfallThrottle, so each
        // lookup makes one request; 2 (not 1) proves the failure is not cached across calls.
        Assert.Equal(2, scryfallMock.GetMatchCount(route));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_PrintingLargerThanCacheLimit_IsNotRetained()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var oversizedSet = new string('s', checked((int)ScryfallTaggerLookupService.PrintingCacheCapacityChars + 1));
        var oversizedPrintingJson = $$"""
{"object":"card","id":"abc123","name":"Thrasios, Triton Hero","set":"{{oversizedSet}}","collector_number":"161"}
""";
        var route = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", oversizedPrintingJson);
        taggerMock.When(HttpMethod.Get, "https://tagger.scryfall.com/card/*").Respond(HttpStatusCode.OK, "text/html", TaggerCsrfHtml);
        taggerMock.When(HttpMethod.Post, "https://tagger.scryfall.com/graphql").Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        var sut = CreateService(scryfallMock, taggerMock);
        const string cardName = "Thrasios, Triton Hero";

        await sut.LookupOracleTagsAsync(cardName, CancellationToken.None);
        await sut.LookupOracleTagsAsync(cardName, CancellationToken.None);

        Assert.Equal(2, scryfallMock.GetMatchCount(route));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_CasingVariant_ReusesPrintingResolution()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var route = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);
        taggerMock.When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161").Respond(HttpStatusCode.OK, "text/html", TaggerCsrfHtml);
        taggerMock.When(HttpMethod.Post, "https://tagger.scryfall.com/graphql").Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        var sut = CreateService(scryfallMock, taggerMock);

        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);
        await sut.LookupOracleTagsAsync("THRASIOS, TRITON HERO", CancellationToken.None);
        await sut.LookupOracleTagsAsync("  Thrasios, Triton Hero  ", CancellationToken.None);

        Assert.Equal(1, scryfallMock.GetMatchCount(route));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_CsrfExpired_RefetchesSession()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        var csrfRoute = taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_ga=test-cookie; Path=/; HttpOnly");
                return r;
            });

        taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        // Use a shared TaggerSessionCache so we can invalidate between calls
        var sessionCache = new TaggerSessionCache(new MemoryCache(new MemoryCacheOptions()));
        var sut = CreateService(scryfallMock, taggerMock, sessionCache);

        // First call — cold, populates session
        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        // Simulate cache eviction (CSRF expired)
        sessionCache.Invalidate();

        // Second call — session gone, must re-fetch CSRF
        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        // CSRF page must have been fetched twice
        Assert.Equal(2, taggerMock.GetMatchCount(csrfRoute));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_GraphQlFails_ReturnsEmptyList()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_ga=test-cookie; Path=/; HttpOnly");
                return r;
            });

        taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(HttpStatusCode.InternalServerError);

        var sut = CreateService(scryfallMock, taggerMock);

        var tags = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        // Graceful degrade: returns empty list, no exception
        Assert.NotNull(tags);
        Assert.Empty(tags);
    }

    [Fact]
    public async Task LookupOracleTagsAsync_GraphQlPostRateLimited_DoesNotRetry()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();
        using var provider = new ServiceCollection().AddDeckFlowResiliencePipelines().BuildServiceProvider();

        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_ga=test-cookie; Path=/; HttpOnly");
                return r;
            });

        var graphqlRoute = taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r.Headers.Add("Retry-After", "1");
                return r;
            });

        var sut = CreateService(scryfallMock, taggerMock,
            pipelineProvider: provider.GetRequiredService<ResiliencePipelineProvider<string>>());

        var tags = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.Empty(tags);
        Assert.Equal(1, taggerMock.GetMatchCount(graphqlRoute));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_PageGetRateLimited_OnlyPipelineRetries()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();
        using var provider = new ServiceCollection().AddDeckFlowResiliencePipelines().BuildServiceProvider();

        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        var pageRoute = taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r.Headers.Add("Retry-After", "0");
                return r;
            });

        var sut = CreateService(scryfallMock, taggerMock,
            pipelineProvider: provider.GetRequiredService<ResiliencePipelineProvider<string>>());

        var tags = await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.Empty(tags);
        Assert.Equal(4, taggerMock.GetMatchCount(pageRoute));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_GraphQlPost_DoesNotWriteManualCookieHeader()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);

        taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_scryfall_tagger_session=stub-cookie; Path=/; HttpOnly");
                return r;
            });

        HttpRequestMessage? capturedPost = null;
        taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(req =>
            {
                capturedPost = req;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(TaggerGraphQlJson, System.Text.Encoding.UTF8, "application/json")
                };
            });

        var sut = CreateService(scryfallMock, taggerMock);
        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.NotNull(capturedPost);
        // Service must NOT manually serialize a Cookie header. The cookie now lives in the
        // SocketsHttpHandler's CookieContainer (Program.cs, Phase 5 BUG-01) and is auto-
        // replayed by the handler — MockHttpMessageHandler bypasses the handler entirely,
        // so this test verifies the service code path only. Live UAT covers cookie replay.
        Assert.False(capturedPost!.Headers.Contains("Cookie"),
            "ScryfallTaggerLookupService must not write a manual Cookie header on the GraphQL POST.");
        // X-CSRF-Token must still be set manually — that one is service-controlled.
        Assert.True(capturedPost.Headers.Contains("X-CSRF-Token"));
    }

    [Fact]
    public async Task LookupOracleTagsAsync_DoesNotIteratePrintings()
    {
        using var scryfallMock = new MockHttpMessageHandler();
        using var taggerMock = new MockHttpMessageHandler();

        var scryfallNamedRoute = scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/named*")
            .Respond(HttpStatusCode.OK, "application/json", ScryfallCardJson);
        scryfallMock
            .When(HttpMethod.Get, "https://api.scryfall.com/cards/search*")
            .Respond(HttpStatusCode.NotFound);

        taggerMock
            .When(HttpMethod.Get, "https://tagger.scryfall.com/card/lea/161")
            .Respond(_ =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK);
                r.Content = new StringContent(TaggerCsrfHtml, System.Text.Encoding.UTF8, "text/html");
                r.Headers.Add("Set-Cookie", "_scryfall_tagger_session=stub-cookie; Path=/; HttpOnly");
                return r;
            });
        taggerMock
            .When(HttpMethod.Post, "https://tagger.scryfall.com/graphql")
            .Respond(HttpStatusCode.OK, "application/json", TaggerGraphQlJson);

        var sut = CreateService(scryfallMock, taggerMock);
        await sut.LookupOracleTagsAsync("Thrasios, Triton Hero", CancellationToken.None);

        Assert.Equal(1, scryfallMock.GetMatchCount(scryfallNamedRoute));
    }
}
