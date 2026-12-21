using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class ModularCardLegalityResolverTests
{
    [Fact]
    public async Task ResolveAsync_EmptyNames_MakesNoUpstreamCall()
    {
        var upstream = new FakeScryfallLegalityResolver();

        var catalog = await CreateResolver(upstream).ResolveAsync([]);

        Assert.Empty(upstream.Requests);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Sol Ring")));
    }

    [Fact]
    public async Task ResolveAsync_NamesWithSameNormalizedKey_SendOneIdentifier()
    {
        var upstream = new FakeScryfallLegalityResolver();

        var catalog = await CreateResolver(upstream).ResolveAsync(["Sol Ring", "sol ring"]);

        Assert.Equal(new[] { "Sol Ring" }, Assert.Single(upstream.Requests));
        var facts = AssertPresent(catalog, "Sol Ring");
        Assert.Equal(facts, AssertPresent(catalog, "sol ring"));
    }

    [Fact]
    public async Task ResolveAsync_SeventyFiveNames_MakesOnePost()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var names = BuildNames(75);

        var catalog = await CreateResolver(upstream).ResolveAsync(WithDuplicates(names));

        Assert.Equal(names, Assert.Single(upstream.Requests));
        Assert.All(names, name => AssertPresent(catalog, name));
    }

    [Fact]
    public async Task ResolveAsync_SeventySixNames_MakesTwoPostsInFirstOccurrenceOrder()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var names = BuildNames(76);

        var catalog = await CreateResolver(upstream).ResolveAsync(WithDuplicates(names));

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal(names.Take(75), upstream.Requests[0]);
        Assert.Equal(new[] { names[75] }, upstream.Requests[1]);
        Assert.All(names, name => AssertPresent(catalog, name));
    }

    [Fact]
    public async Task ResolveAsync_SplitCardRequestedByFullName_SendsFrontFaceAndMatchesBack()
    {
        var card = FakeScryfallLegalityResolver.CreateCard("Fire // Ice") with
        {
            ColorIdentity = ["R", "U"],
            CardFaces = [new("Fire", null, null, null, null, null), new("Ice", null, null, null, null, null)],
        };
        var upstream = Returning(card);

        var catalog = await CreateResolver(upstream).ResolveAsync(["Fire // Ice"]);

        Assert.Equal(new[] { "Fire" }, Assert.Single(upstream.Requests));
        Assert.Equal(new[] { "R", "U" }, AssertPresent(catalog, "Fire // Ice").ColorIdentity);
    }

    [Fact]
    public async Task ResolveAsync_NameWithoutDiacritic_MatchesAccentedCard()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Lim-Dûl's Vault"));

        var catalog = await CreateResolver(upstream).ResolveAsync(["Lim-Dul's Vault"]);

        AssertPresent(catalog, "Lim-Dul's Vault");
    }

    [Fact]
    public async Task ResolveAsync_NotFoundName_IsUnverifiable()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, _, _) => Task.FromResult(Response(request, [], [new(Name: "Missing Card")])),
        };

        var catalog = await CreateResolver(upstream).ResolveAsync(["Missing Card"]);

        Assert.Equal(new[] { "Missing Card" }, Assert.Single(upstream.Requests));
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Missing Card")));
    }

    [Fact]
    public async Task ResolveAsync_CardWithoutCommanderLegality_IsUnverifiable()
    {
        var upstream = Returning(
            FakeScryfallLegalityResolver.CreateCard("Null Legalities") with { Legalities = null },
            FakeScryfallLegalityResolver.CreateCard("Missing Commander") with { Legalities = new Dictionary<string, string> { ["modern"] = "legal" } });

        var catalog = await CreateResolver(upstream).ResolveAsync(["Null Legalities", "Missing Commander"]);

        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Null Legalities")));
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Missing Commander")));
    }

    [Fact]
    public async Task ResolveAsync_CardWithoutColorIdentity_IsUnverifiable()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Sol Ring") with { ColorIdentity = null });

        var catalog = await CreateResolver(upstream).ResolveAsync(["Sol Ring"]);

        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Sol Ring")));
    }

    [Fact]
    public async Task ResolveAsync_CardWithEmptyColorIdentity_IsVerifiedColorless()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Sol Ring") with { ColorIdentity = [] });

        var catalog = await CreateResolver(upstream).ResolveAsync(["Sol Ring"]);

        Assert.Empty(AssertPresent(catalog, "Sol Ring").ColorIdentity);
    }

    [Fact]
    public async Task ResolveAsync_ReturnedCardMatchingNoRequestedName_IsIgnored()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Forest"), FakeScryfallLegalityResolver.CreateCard("Unexpected Card"));

        var catalog = await CreateResolver(upstream).ResolveAsync(["Forest", "Missing Card"]);

        AssertPresent(catalog, "Forest");
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Missing Card")));
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Unexpected Card")));
    }

    [Fact]
    public async Task ResolveAsync_FailedChunk_LeavesThatAndLaterChunksUnverifiable()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 2
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var names = BuildNames(151);

        var catalog = await CreateResolver(upstream).ResolveAsync(names);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal(names.Take(75), upstream.Requests[0]);
        Assert.Equal(names.Skip(75).Take(75), upstream.Requests[1]);
        Assert.All(names.Take(75), name => AssertPresent(catalog, name));
        Assert.All(names.Skip(75), name => Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(name))));
    }

    [Fact]
    public async Task ResolveAsync_ChunkThrows_ReturnsWithoutThrowing()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (_, _, _) => throw new HttpRequestException("Collection failed"),
        };
        var names = BuildNames(76);

        var catalog = await CreateResolver(upstream).ResolveAsync(names);

        Assert.Single(upstream.Requests);
        Assert.All(names, name => Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(name))));
    }

    [Fact]
    public async Task ResolveAsync_CallerCancels_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellation = true };

        var lookup = CreateResolver(upstream).ResolveAsync(["Sol Ring"], cancellation.Token);
        Assert.Single(upstream.Requests);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);
    }

    [Fact]
    public void Constructor_HasNoDirectHttpDependency()
    {
        Type[] forbidden = [typeof(HttpClient), typeof(IHttpClientFactory), typeof(RestClient), typeof(IRestClient)];
        var parameters = typeof(ModularCardLegalityResolver)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .SelectMany(constructor => constructor.GetParameters());

        Assert.DoesNotContain(parameters, parameter => forbidden.Any(type => type.IsAssignableFrom(parameter.ParameterType)));
    }

    [Fact]
    public async Task ResolveAsync_SecondResolveOfSameNames_MakesNoUpstreamCall()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream);
        var names = BuildNames(3);

        var first = await resolver.ResolveAsync(names);
        var second = await resolver.ResolveAsync(names);

        Assert.Single(upstream.Requests);
        Assert.All(names, name => Assert.Same(AssertPresent(first, name), AssertPresent(second, name)));
    }

    [Fact]
    public async Task ResolveAsync_PartiallyCachedNames_RequestsOnlyTheMisses()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream);

        await resolver.ResolveAsync(["A"]);
        var catalog = await resolver.ResolveAsync(["A", "B"]);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal("B", Assert.Single(upstream.Requests[1]));
        AssertPresent(catalog, "A");
        AssertPresent(catalog, "B");
    }

    [Fact]
    public async Task ResolveAsync_NotFoundName_IsNotRequestedAgainWithinOneHour()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = MissingNameUpstream();
        var resolver = CreateResolver(upstream, clock);

        await resolver.ResolveAsync(["Missing Card"]);
        clock.Advance(CachedNameResolution.NegativeCacheTtl - TimeSpan.FromMinutes(1));
        var catalog = await resolver.ResolveAsync(["Missing Card"]);

        Assert.Single(upstream.Requests);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Missing Card")));
    }

    [Fact]
    public async Task ResolveAsync_NotFoundName_IsRequestedAgainOnceTheHourHasElapsed()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = MissingNameUpstream();
        var resolver = CreateResolver(upstream, clock);

        await resolver.ResolveAsync(["Missing Card"]);
        clock.Advance(CachedNameResolution.NegativeCacheTtl);
        var catalog = await resolver.ResolveAsync(["Missing Card"]);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Missing Card")));
    }

    [Fact]
    public async Task ResolveAsync_FoundCard_IsServedFromCacheUntilTwentyFourHours()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream, clock);

        await resolver.ResolveAsync(["Sol Ring"]);
        clock.Advance(CachedNameResolution.PositiveCacheTtl - TimeSpan.FromMinutes(1));
        var cached = await resolver.ResolveAsync(["Sol Ring"]);

        Assert.Single(upstream.Requests);
        AssertPresent(cached, "Sol Ring");
        clock.Advance(TimeSpan.FromMinutes(1));
        var refreshed = await resolver.ResolveAsync(["Sol Ring"]);
        Assert.Equal(2, upstream.Requests.Count);
        AssertPresent(refreshed, "Sol Ring");
    }

    [Fact]
    public async Task ResolveAsync_FailedChunk_CachesNothing()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 1
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var resolver = CreateResolver(upstream, clock);

        var failed = await resolver.ResolveAsync(["Sol Ring"]);
        Assert.Null(failed.GetFacts(CardNormalizer.Normalize("Sol Ring")));
        clock.Advance(TimeSpan.FromMinutes(3));
        var recovered = await resolver.ResolveAsync(["Sol Ring"]);

        Assert.Equal(2, upstream.Requests.Count);
        AssertPresent(recovered, "Sol Ring");
    }

    [Fact]
    public async Task ResolveAsync_UnmatchedName_IsNotCached()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Forest"));
        var resolver = CreateResolver(upstream);

        await resolver.ResolveAsync(["Sol Ring"]);
        var catalog = await resolver.ResolveAsync(["Sol Ring"]);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Sol Ring")));
    }

    [Fact]
    public async Task FactsCache_BeyondMaxEntries_StaysBoundedWithoutThrowing()
    {
        var cache = new ModularLegalityFactsCache(new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var catalog = await CreateResolver(new FakeScryfallLegalityResolver()).ResolveAsync(["Sol Ring"]);
        var facts = AssertPresent(catalog, "Sol Ring");

        for (var index = 0; index < ModularLegalityFactsCache.MaxEntries + 5; index++)
        {
            cache.SetPositive($"Card {index}", facts);
        }

        Assert.True(cache.Count <= ModularLegalityFactsCache.MaxEntries);
    }

    [Fact]
    public async Task ResolveAsync_NullFactsCard_IsNotCached()
    {
        var upstream = Returning(FakeScryfallLegalityResolver.CreateCard("Sol Ring") with { Legalities = new Dictionary<string, string>() });
        var resolver = CreateResolver(upstream);

        await resolver.ResolveAsync(["Sol Ring"]);
        var catalog = await resolver.ResolveAsync(["Sol Ring"]);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Sol Ring")));
    }

    [Fact]
    public async Task ResolveAsync_LaterChunkFails_EarlierChunkStaysCached()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 2
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var resolver = CreateResolver(upstream, clock);
        var names = BuildNames(76);

        await resolver.ResolveAsync(names);
        clock.Advance(TimeSpan.FromMinutes(3));
        var catalog = await resolver.ResolveAsync(names.Take(75).ToArray());

        Assert.Equal(2, upstream.Requests.Count);
        Assert.All(names.Take(75), name => AssertPresent(catalog, name));
    }

    private static FakeScryfallLegalityResolver MissingNameUpstream()
        => new() { Respond = (request, _, _) => Task.FromResult(Response(request, [], [new(Name: "missing card")])) };

    [Fact]
    public async Task ResolveAsync_BudgetExpires_ReturnsWithEveryMissUnverifiable()
    {
        using var caller = new CancellationTokenSource();
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellation = true };
        var resolver = CreateResolver(upstream, TimeProvider.System, TimeSpan.FromMilliseconds(50));
        var names = new[] { "X", "Y" };
        var lookup = resolver.ResolveAsync(names, caller.Token);
        try
        {
            // Why: The guard only proves the 50 ms budget returns before caller cancellation.
            // A 2 s guard lost the race on a loaded CI runner.
            Assert.Same(lookup, await Task.WhenAny(lookup, Task.Delay(TimeSpan.FromSeconds(30))));
            var catalog = await lookup;
            Assert.All(names, name => Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(name))));
        }
        finally
        {
            caller.Cancel();
        }
    }

    [Theory]
    [InlineData("/Bolt")]
    [InlineData("// Ice")]
    public async Task ResolveAsync_BlankFaceIdentifier_IsNotSentUpstream(string name)
    {
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream);

        var catalog = await resolver.ResolveAsync([name]);
        await resolver.ResolveAsync([name]);

        Assert.Empty(upstream.Requests);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(name)));
    }

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(302)]
    public async Task ResolveAsync_NonHealthFailureStatus_DoesNotSetOutageMarker(int status)
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 1
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = (HttpStatusCode)status }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var resolver = CreateResolver(upstream);
        var first = await resolver.ResolveAsync(["X"]);
        var second = await resolver.ResolveAsync(["X", "Y"]);

        Assert.Null(first.GetFacts(CardNormalizer.Normalize("X")));
        Assert.Equal(2, upstream.Requests.Count);
        AssertPresent(second, "X");
        AssertPresent(second, "Y");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(200)]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task ResolveAsync_UpstreamHealthFailure_SetsOutageMarker(int status)
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, _, _) => Task.FromResult(
                new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = (HttpStatusCode)status }),
        };
        var resolver = CreateResolver(upstream);
        await resolver.ResolveAsync(["X"]);
        await resolver.ResolveAsync(["Y"]);

        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task ResolveAsync_AfterOutage_MakesNoUpstreamCallForTwoMinutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 2
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var resolver = CreateResolver(upstream, clock);
        await resolver.ResolveAsync(["X"]);
        await resolver.ResolveAsync(["Y"]);
        clock.Advance(ModularCardLegalityResolver.OutageBackoff - TimeSpan.FromSeconds(1));

        var catalog = await resolver.ResolveAsync(["X", "Z"]);

        Assert.Equal(2, upstream.Requests.Count);
        AssertPresent(catalog, "X");
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Z")));
    }

    [Fact]
    public async Task ResolveAsync_OutageMarkerExpires_CallsResumeAfterTwoMinutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 1
                ? new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }
                : Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList())),
        };
        var resolver = CreateResolver(upstream, clock);
        await resolver.ResolveAsync(["X"]);
        clock.Advance(ModularCardLegalityResolver.OutageBackoff);

        var catalog = await resolver.ResolveAsync(["X"]);

        Assert.Equal(2, upstream.Requests.Count);
        AssertPresent(catalog, "X");
    }

    [Fact]
    public async Task ResolveAsync_BudgetExpiresBeforeAdmission_DoesNotSetOutageMarker()
    {
        using var caller = new CancellationTokenSource();
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch, useManualTimers: true);
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellationOnCall = 1, WaitBeforeAdmission = true };
        var resolver = CreateResolver(upstream, clock);
        var lookup = resolver.ResolveAsync(["X"], caller.Token);
        try
        {
            Assert.Single(upstream.Requests);
            Assert.Equal(0, upstream.AdmittedRequests);
            clock.Advance(ModularCardLegalityResolver.DefaultLookupBudget + TimeSpan.FromSeconds(1));
            await lookup.WaitAsync(TimeSpan.FromSeconds(2));
            var catalog = await resolver.ResolveAsync(["Y"]);
            Assert.Equal(2, upstream.Requests.Count);
            AssertPresent(catalog, "Y");
        }
        finally
        {
            caller.Cancel();
        }
    }

    [Fact]
    public async Task ResolveAsync_BudgetExpiresAfterRequestAdmitted_SetsOutageMarker()
    {
        using var caller = new CancellationTokenSource();
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch, useManualTimers: true);
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellationOnCall = 1 };
        var resolver = CreateResolver(upstream, clock);
        var lookup = resolver.ResolveAsync(["X"], caller.Token);
        try
        {
            Assert.Equal(1, upstream.AdmittedRequests);
            clock.Advance(ModularCardLegalityResolver.DefaultLookupBudget + TimeSpan.FromSeconds(1));
            await lookup.WaitAsync(TimeSpan.FromSeconds(2));
            var catalog = await resolver.ResolveAsync(["Y"]);
            Assert.Single(upstream.Requests);
            Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Y")));
        }
        finally
        {
            caller.Cancel();
        }
    }

    [Fact]
    public void DefaultMaxUpstreamNames_IsOneHundredFifty()
    {
        Assert.Equal(150, ModularCardLegalityResolver.DefaultMaxUpstreamNames);
    }

    [Fact]
    public async Task ResolveAsync_MoreThanCapNames_SendsOnlyTheFirstCapNames()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var cap = ModularCardLegalityResolver.DefaultMaxUpstreamNames;
        var expectedRequests = (cap + ScryfallLimits.CollectionBatchSize - 1) / ScryfallLimits.CollectionBatchSize;
        var names = BuildNames(cap + 1);

        var catalog = await resolver.ResolveAsync(names);

        Assert.Equal(ModularCardLegalityResolver.DefaultMaxUpstreamNames, upstream.Requests.SelectMany(chunk => chunk).Count());
        Assert.Equal(expectedRequests, upstream.Requests.Count);
        Assert.Equal(names.SkipLast(1), upstream.Requests.SelectMany(chunk => chunk));
        Assert.All(names.SkipLast(1), name => AssertPresent(catalog, name));
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(names[^1])));
        var recovered = await resolver.ResolveAsync([names[^1]]);
        Assert.Equal(expectedRequests + 1, upstream.Requests.Count);
        Assert.Equal(new[] { names[^1] }, upstream.Requests[^1]);
        AssertPresent(recovered, names[^1]);
    }

    [Fact]
    public async Task ResolveAsync_TimeoutRejected_SetsOutageMarker()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (_, _, _) => throw new Polly.Timeout.TimeoutRejectedException(),
        };
        var resolver = CreateResolver(upstream, clock);
        await resolver.ResolveAsync(["X"]);
        clock.Advance(ModularCardLegalityResolver.OutageBackoff - TimeSpan.FromSeconds(1));

        var catalog = await resolver.ResolveAsync(["Y"]);

        Assert.Single(upstream.Requests);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Y")));
    }

    [Fact]
    public async Task ResolveAsync_UnrelatedCancellation_SetsOutageMarker()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (_, _, _) => throw new TaskCanceledException(),
        };
        var resolver = CreateResolver(upstream, clock);
        await resolver.ResolveAsync(["X"]);
        clock.Advance(ModularCardLegalityResolver.OutageBackoff - TimeSpan.FromSeconds(1));

        var catalog = await resolver.ResolveAsync(["Y"]);

        Assert.Single(upstream.Requests);
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize("Y")));
    }

    [Fact]
    public async Task ResolveAsync_CachedNamesPlusMoreThanCapMisses_CachedKeepFactsAndOnlyCapMissesGoUpstream()
    {
        var upstream = new FakeScryfallLegalityResolver();
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        string[] cachedNames = ["Cached X", "Cached Y"];
        await resolver.ResolveAsync(cachedNames);
        var cap = ModularCardLegalityResolver.DefaultMaxUpstreamNames;
        var misses = BuildNames(cap + 1);

        var catalog = await resolver.ResolveAsync([.. cachedNames, .. misses]);

        Assert.Equal(misses.Take(cap), upstream.Requests.Skip(1).SelectMany(chunk => chunk));
        Assert.All(cachedNames, name => AssertPresent(catalog, name));
        Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(misses[^1])));
    }

    [Fact]
    public async Task ResolveAsync_CallerCancels_SetsNoMarkerAndCachesNothing()
    {
        using var caller = new CancellationTokenSource();
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellationOnCall = 1 };
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var lookup = resolver.ResolveAsync(["X", "Y"], caller.Token);
        Assert.Single(upstream.Requests);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);

        var catalog = await resolver.ResolveAsync(["X", "Y"]);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal(new[] { "X", "Y" }, upstream.Requests[^1]);
        AssertPresent(catalog, "X");
        AssertPresent(catalog, "Y");
    }

    [Fact]
    public async Task ResolveAsync_EmptyPayload_LeavesNamesUnverifiable()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, _, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse([], null),
            }),
        };
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var names = new[] { "X", "Y" };

        var catalog = await resolver.ResolveAsync(names);
        Assert.All(names, name => Assert.Null(catalog.GetFacts(CardNormalizer.Normalize(name))));
        await resolver.ResolveAsync(names);

        Assert.Equal(2, upstream.Requests.Count);
    }

    [Fact]
    public async Task ResolveAsync_CallerCancelsDuringSecondChunk_KeepsOnlyFirstChunkCached()
    {
        using var caller = new CancellationTokenSource();
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellationOnCall = 2 };
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var names = BuildNames(76);
        var lookup = resolver.ResolveAsync(names, caller.Token);
        Assert.Equal(2, upstream.Requests.Count);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup);

        var catalog = await resolver.ResolveAsync(names);

        Assert.Equal(3, upstream.Requests.Count);
        Assert.Equal(new[] { names[^1] }, upstream.Requests[^1]);
        Assert.All(names, name => AssertPresent(catalog, name));
    }

    [Fact]
    public async Task ResolveAsync_ConcurrentResolves_EachReturnCompleteSnapshot()
    {
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = async (request, names, call) =>
            {
                if (call == 2)
                {
                    bothStarted.SetResult();
                }

                await bothStarted.Task;
                return Response(request, names.Select(name => FakeScryfallLegalityResolver.CreateCard(name)).ToList());
            },
        };
        var resolver = CreateResolver(upstream, new FakeTimeProvider(DateTimeOffset.UnixEpoch));
        var first = new[] { "X", "Y" };
        var second = new[] { "Z", "A" };

        var catalogs = await Task.WhenAll(resolver.ResolveAsync(first), resolver.ResolveAsync(second));

        Assert.Equal(2, upstream.Requests.Count);
        Assert.All(first, name =>
        {
            AssertPresent(catalogs[0], name);
            Assert.Null(catalogs[1].GetFacts(CardNormalizer.Normalize(name)));
        });
        Assert.All(second, name =>
        {
            AssertPresent(catalogs[1], name);
            Assert.Null(catalogs[0].GetFacts(CardNormalizer.Normalize(name)));
        });
    }

    private static ModularCardLegalityResolver CreateResolver(FakeScryfallLegalityResolver upstream, TimeProvider? timeProvider = null, TimeSpan? lookupBudget = null)
        => new(upstream, NullLogger<ModularCardLegalityResolver>.Instance, timeProvider: timeProvider, lookupBudget: lookupBudget);

    private static ModularCardLegalityFacts AssertPresent(IModularCardLegalityCatalog catalog, string name)
        => Assert.IsType<ModularCardLegalityFacts>(catalog.GetFacts(CardNormalizer.Normalize(name)));

    private static string[] BuildNames(int count)
        => new[] { "Sol Ring" }.Concat(Enumerable.Range(2, count - 1).Select(index => $"Card {index}")).ToArray();

    private static string[] WithDuplicates(string[] names)
    {
        var input = names.ToList();
        input.Insert(70, "sol ring");
        input.Insert(10, "Sol Ring");
        return input.ToArray();
    }

    private static FakeScryfallLegalityResolver Returning(params ScryfallCard[] cards)
        => new() { Respond = (request, _, _) => Task.FromResult(Response(request, cards.ToList())) };

    private static RestResponse<ScryfallCollectionResponse> Response(
        RestRequest request, List<ScryfallCard> cards, List<ScryfallCollectionNameIdentifier>? notFound = null)
        => new(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(cards, notFound ?? []),
        };


}
