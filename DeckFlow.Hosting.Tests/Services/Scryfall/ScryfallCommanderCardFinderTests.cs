using System.Net;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Registry;
using Polly.Timeout;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Scryfall;

public sealed class ScryfallCommanderCardFinderTests
{
    [Fact]
    public async Task SuggestAsync_OneLetter_NoRequest()
    {
        using var harness = new Harness();

        Assert.Empty(await harness.Finder.SuggestAsync(" S ", []));
        Assert.Empty(harness.SearchRequests);
    }

    [Fact]
    public async Task SuggestAsync_Query_HasLegalityColorsAndQuotedName()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Swords to Plowshares")) };

        await harness.Finder.SuggestAsync(" swords to ", ["W", "U"]);

        var request = Assert.Single(harness.SearchRequests);
        Assert.Contains("legal:commander", Query(request));
        Assert.Contains("-is:extra game:paper id<=wu name:\"swords to\"", Query(request));
        AssertSearchRequest(request);
    }

    [Fact]
    public async Task SuggestAsync_Colorless_UsesIdC()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Sol Ring")) };

        await harness.Finder.SuggestAsync("sol ring", []);

        Assert.EndsWith("id:c name:\"sol ring\"", Query(Assert.Single(harness.SearchRequests)));
    }

    [Fact]
    public async Task SuggestAsync_QuoteInText_CannotAddClauses()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Test Card")) };

        await harness.Finder.SuggestAsync("x\\\" or t:land", []);

        var query = Query(Assert.Single(harness.SearchRequests));
        Assert.Equal("name:\"x or t:land\"", query[query.IndexOf(" name:", StringComparison.Ordinal)..].TrimStart());
    }

    [Fact]
    public async Task SuggestAsync_SameTextTwice_OneRequest()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Sol Ring")) };

        var first = await harness.Finder.SuggestAsync("Sol Ring", []);
        var second = await harness.Finder.SuggestAsync(" sol RING ", []);

        Assert.Equal(first.ToArray(), second.ToArray());
        Assert.Single(first);
        Assert.Single(harness.SearchRequests);
    }

    [Fact]
    public async Task SuggestAsync_CacheExpiresAfterTenMinutes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var harness = new Harness(cacheOptions: new MemoryCacheOptions { Clock = new TimeProviderSystemClock(clock) });
        var original = Card("Sol Ring");
        var refreshed = Card("Sol Ring");
        harness.Search = (_, _) => SearchResponse(original);

        Assert.Equal(Guid.Parse(original.Id!), Assert.Single(await harness.Finder.SuggestAsync("sol ring", [])).CardId);

        harness.Search = (_, _) => SearchResponse(refreshed);
        clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Equal(Guid.Parse(original.Id!), Assert.Single(await harness.Finder.SuggestAsync("sol ring", [])).CardId);
        Assert.Single(harness.SearchRequests);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(Guid.Parse(refreshed.Id!), Assert.Single(await harness.Finder.SuggestAsync("sol ring", [])).CardId);
        Assert.Equal(2, harness.SearchRequests.Count);
    }

    [Fact]
    public async Task SuggestAsync_ColorOrder_SharesCache()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Test Card")) };

        await harness.Finder.SuggestAsync("card", ["U", "W"]);
        await harness.Finder.SuggestAsync("card", ["W", "U"]);

        Assert.Contains("id<=wu", Query(Assert.Single(harness.SearchRequests)));
    }

    [Fact]
    public async Task SuggestAsync_DifferentColors_SeparateRequests()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Test Card")) };

        await harness.Finder.SuggestAsync("card", ["W"]);
        await harness.Finder.SuggestAsync("card", ["U"]);

        Assert.Collection(harness.SearchRequests,
            request => Assert.Contains("id<=w", Query(request)),
            request => Assert.Contains("id<=u", Query(request)));
    }

    [Fact]
    public async Task SuggestAsync_BothSearchesNotFound_CachesEmptyResult()
    {
        using var harness = new Harness
        {
            Search = (request, _) => new(request)
            {
                StatusCode = HttpStatusCode.NotFound,
                ResponseStatus = ResponseStatus.Error,
                ErrorException = new HttpRequestException(),
                Data = new([Card("Unexpected")])
            }
        };

        Assert.Empty(await harness.Finder.SuggestAsync("missing", []));
        Assert.Equal(2, harness.SearchRequests.Count);
        Assert.Empty(await harness.Finder.SuggestAsync("missing", []));
        Assert.Equal(2, harness.SearchRequests.Count);
    }

    [Fact]
    public async Task SuggestAsync_HttpNotFoundWithErrorBody_ReturnsEmpty()
    {
        using var harness = new Harness(HttpResponse(HttpStatusCode.NotFound,
            """{"object":"error","code":"not_found","status":404,"details":"No cards found matching that search"}"""));
        harness.HttpHandler.Enqueue(HttpResponse(HttpStatusCode.NotFound,
            """{"object":"error","code":"not_found","status":404,"details":"No cards found matching that search"}"""));

        Assert.Empty(await harness.Finder.SuggestAsync("missing", []));
        Assert.Equal(2, harness.HttpHandler.RecordedRequests.Count);
    }

    [Theory]
    [InlineData(true, "lim-dul", "name:lim-dul", "Lim-Dûl the Necromancer")]
    [InlineData(true, "dandan", "name:dandan", "Dandân")]
    [InlineData(false, "seance", "name:seance", "Séance")]
    [InlineData(false, "jotun gr", "name:jotun name:gr", "Jötun Grunt")]
    public async Task SuggestAsync_PhraseHasNoCards_SearchesUnquotedWords(
        bool notFound, string text, string clauses, string cardName)
    {
        using var harness = new Harness();
        harness.Search = (request, _) =>
        {
            if (harness.SearchRequests.Count > 1)
            {
                return SearchResponse(Card(cardName));
            }

            return notFound ? new(request) { StatusCode = HttpStatusCode.NotFound } : SearchResponse();
        };

        Assert.Equal(cardName, Assert.Single(await harness.Finder.SuggestAsync(text, ["W", "U"])).Name);

        var pool = CommanderPoolClauses(["W", "U"]);
        Assert.Collection(harness.SearchRequests,
            request => Assert.Equal($"{pool} name:\"{text}\"", Query(request)),
            request =>
            {
                Assert.Equal($"{pool} {clauses}", Query(request));
                AssertSearchRequest(request);
            });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public async Task SuggestAsync_WordMatches_PromoteFoldedSubstringBeforeTakingTwenty(int precedingCards)
    {
        var otherCards = Enumerable.Range(0, precedingCards).Select(index => Card($"Other {index}")).ToArray();
        var mary = Card("Mary Read and Anne Bonny");
        var dandan = Card("Dandân");
        using var harness = new Harness();
        harness.Search = (_, _) => harness.SearchRequests.Count == 1
            ? SearchResponse()
            : SearchResponse([
                Card("Dandân") with { Id = "bad" },
                Card("Dandân Banned", legality: "banned"),
                mary,
                .. otherCards,
                dandan,
                Card("DANDÂN")]);

        var choices = await harness.Finder.SuggestAsync("DANDAN", []);

        Assert.Equal(Guid.Parse(dandan.Id!), choices[0].CardId);
        Assert.Equal(new[] { dandan.Name, mary.Name }.Concat(otherCards.Take(18).Select(card => card.Name)),
            choices.Select(card => card.Name));
    }

    [Theory]
    [InlineData("\"dandan\"", "dandan", "name:dandan", "Dandân")]
    [InlineData("jotun’s", "jotun's", "name:jotun's", "Jötun's Grasp")]
    [InlineData("jotun  gr", "jotun gr", "name:jotun name:gr", "Jötun Grunt")]
    [InlineData("Lim-Du\u0302l", "Lim-Dûl", "name:Lim-Dûl", "Lim-Dûl the Necromancer")]
    public async Task SuggestAsync_VariantTyping_PromotesMatchAndSharesCache(
        string typed, string clean, string clauses, string matchingName)
    {
        var otherCards = Enumerable.Range(0, 21).Select(index => Card($"Other {index}")).ToArray();
        using var harness = new Harness();
        harness.Search = (_, _) => harness.SearchRequests.Count == 1
            ? SearchResponse()
            : SearchResponse([.. otherCards, Card(matchingName)]);

        var choices = await harness.Finder.SuggestAsync(typed, []);
        var cached = await harness.Finder.SuggestAsync(clean, []);

        Assert.Equal(new[] { matchingName }.Concat(otherCards.Take(19).Select(card => card.Name)),
            choices.Select(card => card.Name));
        Assert.Equal(choices.ToArray(), cached.ToArray());
        Assert.Collection(harness.SearchRequests,
            request => Assert.EndsWith($" name:\"{clean}\"", Query(request), StringComparison.Ordinal),
            request => Assert.EndsWith($" {clauses}", Query(request), StringComparison.Ordinal));
    }

    [Fact]
    public async Task SuggestAsync_InvalidUnicode_StillCleansAndSearches()
    {
        using var harness = new Harness { Search = (_, _) => SearchResponse(Card("Test Card")) };

        Assert.Single(await harness.Finder.SuggestAsync(" \"ab\uD800  cd\" ", []));

        Assert.EndsWith(" name:\"ab\uD800 cd\"", Query(Assert.Single(harness.SearchRequests)));
    }

    [Theory]
    [InlineData("x\" or t:land", "name:x name:or name:t name:land")]
    [InlineData("/a.*/", "name:a")]
    [InlineData("(foo) -bar", "name:foo name:bar")]
    [InlineData("'-D’Ârc-’ 2--Hit --''", "name:D'Ârc name:2--Hit")]
    public async Task SuggestAsync_WordSearch_UserTextOnlyAddsNameClauses(string text, string clauses)
    {
        using var harness = new Harness();

        Assert.Empty(await harness.Finder.SuggestAsync(text, []));

        var pool = CommanderPoolClauses([]);
        Assert.Equal(2, harness.SearchRequests.Count);
        Assert.Equal($"{pool} {clauses}", Query(harness.SearchRequests[1]));
    }

    [Fact]
    public async Task SuggestAsync_PunctuationOnly_SkipsWordSearch()
    {
        using var harness = new Harness();

        Assert.Empty(await harness.Finder.SuggestAsync("’- /.*", []));

        Assert.EndsWith("name:\"'- /.*\"", Query(Assert.Single(harness.SearchRequests)));
    }

    [Fact]
    public async Task SuggestAsync_WordSearchServerError_ThrowsWithoutCaching()
    {
        using var harness = new Harness();
        harness.Search = (request, _) => harness.SearchRequests.Count switch
        {
            2 => new(request) { StatusCode = HttpStatusCode.InternalServerError },
            4 => SearchResponse(Card("Séance")),
            _ => SearchResponse()
        };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("seance", []));
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
        Assert.Equal(2, harness.SearchRequests.Count);
        Assert.Equal("Séance", Assert.Single(await harness.Finder.SuggestAsync("seance", [])).Name);
        Assert.Equal(4, harness.SearchRequests.Count);
    }

    [Fact]
    public async Task SuggestAsync_HttpServerError_Throws()
    {
        using var harness = new Harness(HttpResponse(HttpStatusCode.InternalServerError,
            """{"object":"error","code":"internal_server_error","status":500,"details":"Server error"}"""));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("card", []));

        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
    }

    [Fact]
    public async Task SuggestAsync_HttpSuccess_UsesSearchUrlAndReturnsCard()
    {
        var cardId = Guid.NewGuid();
        using var harness = new Harness(HttpResponse(HttpStatusCode.OK, $$$"""
            {"object":"list","total_cards":1,"has_more":false,"data":[
                {"object":"card","id":"{{{cardId}}}","name":"Swords to Plowshares","type_line":"Instant",
                 "color_identity":["W"],"legalities":{"commander":"legal"}}
            ]}
            """));

        var result = await harness.Finder.SuggestAsync("swords to", ["W", "U"]);

        Assert.Equal(new CommanderCardChoice(cardId, "Swords to Plowshares"), Assert.Single(result));
        var request = Assert.Single(harness.HttpHandler.RecordedRequests);
        Assert.Equal("GET", request.Method);
        Assert.NotNull(request.RequestUri);
        Assert.Equal("/cards/search", request.RequestUri.AbsolutePath);
        var pool = CommanderPoolClauses(["W", "U"]);
        Assert.Equal($"{pool} name:\"swords to\"", QueryHelpers.ParseQuery(request.RequestUri.Query)["q"].ToString());
    }

    [Fact]
    public async Task SuggestAsync_DefaultPath_UsesSearchThrottleAndScryfallPipelineForBothRequests()
    {
        var pipeline = new RecordingPipelineProvider();
        using var harness = new Harness(HttpResponse(HttpStatusCode.NotFound, "{}"), pipeline);
        harness.HttpHandler.Enqueue(HttpResponse(HttpStatusCode.OK, """
            {"object":"list","total_cards":0,"has_more":false,"data":[]}
            """));

        var before = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Search);
        Assert.Empty(await harness.Finder.SuggestAsync("dandan", []));
        var after = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Search);

        Assert.Equal("scryfall", Assert.Single(pipeline.Keys));
        Assert.Equal(2, harness.HttpHandler.CallCount);
        Assert.Collection(pipeline.Calls,
            phrase =>
            {
                Assert.Equal(HttpStatusCode.NotFound, phrase.StatusCode);
            },
            words =>
            {
                Assert.True(words.LastCallUtc > before);
                Assert.True(after > words.LastCallUtc);
                Assert.Equal(HttpStatusCode.OK, words.StatusCode);
            });
    }

    [Fact]
    public async Task SuggestAsync_ServerError_Throws()
    {
        using var harness = new Harness { Search = (request, _) => new(request) { StatusCode = HttpStatusCode.InternalServerError } };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("card", []));
        Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);

        harness.Search = (_, _) => SearchResponse(Card("Card"));
        Assert.Single(await harness.Finder.SuggestAsync("card", []));
        Assert.Equal(2, harness.SearchRequests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, ResponseStatus.Completed)]
    [InlineData((HttpStatusCode)0, ResponseStatus.Error)]
    public async Task SuggestAsync_MissingDataOrTransportError_Throws(HttpStatusCode statusCode, ResponseStatus responseStatus)
    {
        using var harness = new Harness
        {
            Search = (request, _) => new(request) { StatusCode = statusCode, ResponseStatus = responseStatus }
        };

        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("card", []));
    }

    [Fact]
    public async Task SuggestAsync_HttpSuccessWithResponseError_Throws()
    {
        var failure = new HttpRequestException("Unreadable body.");
        using var harness = new Harness
        {
            Search = (request, _) => new(request)
            {
                StatusCode = HttpStatusCode.OK,
                ErrorException = failure,
                Data = new([Card("Unexpected")])
            }
        };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("card", []));

        Assert.Same(failure, error.InnerException);
    }

    [Fact]
    public async Task SuggestAsync_Cancelled_ThrowsCanceled()
    {
        using var cts = new CancellationTokenSource();
        using var harness = new Harness
        {
            Search = (request, _) =>
            {
                cts.Cancel();
                return new(request) { StatusCode = 0, ResponseStatus = ResponseStatus.Aborted };
            }
        };

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.Finder.SuggestAsync("card", [], cts.Token));
        Assert.Equal(cts.Token, error.CancellationToken);
        Assert.Single(harness.SearchRequests);
    }

    [Fact]
    public async Task SuggestAsync_Timeout_ThrowsHttpRequestException()
    {
        var timeout = new TimeoutRejectedException("Scryfall timeout");
        using var harness = new Harness { Search = (_, _) => throw timeout };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.SuggestAsync("card", []));

        Assert.Same(timeout, error.InnerException);
    }

    [Fact]
    public async Task SuggestAsync_FiltersInvalidIdsAndBansBeforeTakingTwentyDistinctCards()
    {
        var first = Card("Card First", legality: null);
        var remaining = Enumerable.Range(1, 22).Select(index => Card($"Card {index}")).ToArray();
        using var harness = new Harness
        {
            Search = (_, _) => SearchResponse([
                Card("Invalid") with { Id = "bad" },
                Card("Empty") with { Id = Guid.Empty.ToString() },
                Card("Dockside Extortionist"),
                first,
                Card("card first"),
                .. remaining])
        };

        var choices = await harness.Finder.SuggestAsync("card", []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(first.Id!), first.Name), choices[0]);
        Assert.Equal(remaining.Take(19).Select(card => card.Name), choices.Skip(1).Select(card => card.Name));
    }

    [Fact]
    public async Task GetColorIdentityAsync_TwoCommanders_JoinsColors()
    {
        using var harness = new Harness
        {
            Collection = CollectionResponse(Card("First", ["G", "U"]), Card("Second", ["R", "U", "W", "B"]))
        };

        Assert.Equal(new[] { "W", "U", "B", "R", "G" }, await harness.Finder.GetColorIdentityAsync(["First", "Second"]));
        Assert.Single(harness.CollectionRequests);
        Assert.Empty(harness.FallbackNames);
    }

    [Fact]
    public async Task GetColorIdentityAsync_UnknownCommander_Throws()
    {
        using var harness = new Harness { Collection = CollectionResponse(Card("First", ["U"])) };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Finder.GetColorIdentityAsync(["First", "Missing"]));

        Assert.Contains("Missing", error.Message);
        Assert.Equal("Missing", Assert.Single(harness.FallbackNames));
    }

    [Fact]
    public async Task GetColorIdentityAsync_NullIdentity_Throws()
    {
        using var harness = new Harness { Collection = CollectionResponse(Card("Unknown") with { ColorIdentity = null }) };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Finder.GetColorIdentityAsync(["Unknown"]));

        Assert.Contains("Unknown", error.Message);
    }

    [Fact]
    public async Task ResolveAsync_OneBadName_ReturnsRestAndReason()
    {
        var solRing = Card("Sol Ring");
        var island = Card("Island");
        using var harness = new Harness { Collection = CollectionResponse(island, solRing) };

        var result = await harness.Finder.ResolveAsync(["Sol Ring", "Bad Name", " ", "Island", "sol ring"], ["U"]);

        Assert.Equal(
            new[] { new CommanderCardChoice(Guid.Parse(solRing.Id!), "Sol Ring"), new CommanderCardChoice(Guid.Parse(island.Id!), "Island") },
            result.Found);
        Assert.Equal(new CommanderCardRejection("Bad Name", "No card has this name."), Assert.Single(result.Rejected));
        Assert.Equal("Bad Name", Assert.Single(harness.FallbackNames));
    }

    [Fact]
    public async Task ResolveAsync_RepeatedBadName_SearchesAndRejectsOnce()
    {
        using var harness = new Harness();

        var result = await harness.Finder.ResolveAsync(["Missing", "mISSING", " Missing "], []);

        Assert.Empty(result.Found);
        Assert.Single(result.Rejected);
        Assert.Equal("Missing", Assert.Single(harness.FallbackNames));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task Lookup_CollectionAndFallback_WrapTimeoutButPreserveCallerCancellation(
        bool getColorIdentity, bool failInFallback, bool cancelCaller)
    {
        using var cts = new CancellationTokenSource();
        var timeout = new TimeoutRejectedException("Scryfall timeout");
        using var harness = new Harness
        {
            OnCollection = failInFallback ? null : Fail,
            Fallback = (_, token) =>
            {
                Fail(token);
                return null;
            }
        };

        Task Lookup() => getColorIdentity
            ? harness.Finder.GetColorIdentityAsync(["Missing"], cts.Token)
            : harness.Finder.ResolveAsync(["Missing"], [], cts.Token);

        if (cancelCaller)
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(Lookup);
            Assert.Equal(cts.Token, error.CancellationToken);
        }
        else
        {
            var error = await Assert.ThrowsAsync<HttpRequestException>(Lookup);
            Assert.Same(timeout, error.InnerException);
        }

        Assert.Single(harness.CollectionRequests);
        Assert.Equal(failInFallback ? 1 : 0, harness.FallbackNames.Count);

        void Fail(CancellationToken token)
        {
            if (cancelCaller)
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
            }

            throw timeout;
        }
    }

    [Fact]
    public async Task ResolveAsync_OffColorAndBanned_HaveOwnReasons()
    {
        using var harness = new Harness
        {
            Collection = CollectionResponse(Card("Dockside Extortionist", ["R"]), Card("Off Color", ["G"], "banned"))
        };

        var result = await harness.Finder.ResolveAsync(["Off Color", "Dockside Extortionist"], ["R"]);

        Assert.Empty(result.Found);
        Assert.Equal(new[]
        {
            new CommanderCardRejection("Off Color", "Outside the commanders' colors."),
            new CommanderCardRejection("Dockside Extortionist", "Not legal in Commander.")
        }, result.Rejected);
    }

    [Fact]
    public async Task ResolveAsync_NoLegalityData_SaysUnknown()
    {
        using var harness = new Harness { Collection = CollectionResponse(Card("Unknown", legality: null)) };

        var result = await harness.Finder.ResolveAsync(["Unknown"], []);

        Assert.Empty(result.Found);
        Assert.Equal(new CommanderCardRejection("Unknown", "Commander legality is unknown."), Assert.Single(result.Rejected));
    }

    [Fact]
    public async Task ResolveAsync_AccentsAndFrontFace_Match()
    {
        var card = Card("Álpha // Béta");
        using var harness = new Harness { Collection = CollectionResponse(card) };

        var result = await harness.Finder.ResolveAsync(["alpha", "ALPHA // beta"], []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(card.Id!), card.Name), Assert.Single(result.Found));
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.FallbackNames);
    }

    [Theory]
    [InlineData("Smugglers Copter", "Smuggler's Copter")]
    [InlineData("Lim Duls Vault", "Lim-Dûl's Vault")]
    [InlineData("Borrowing 100000 Arrows", "Borrowing 100,000 Arrows")]
    [InlineData("Solring", "Sol Ring")]
    public async Task ResolveAsync_MissingPunctuation_UsesCollectionMatch(string name, string cardName)
    {
        var card = Card(cardName);
        using var harness = new Harness { Collection = CollectionResponse(card) };

        var result = await harness.Finder.ResolveAsync([name], []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(card.Id!), card.Name), Assert.Single(result.Found));
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.FallbackNames);
    }

    [Theory]
    [InlineData("Smuggler’s Copter")]
    [InlineData("Smuggler`s Copter")]
    public async Task ResolveAsync_OtherApostrophes_StillMatch(string name)
    {
        var card = Card("Smuggler's Copter");
        using var harness = new Harness { Collection = CollectionResponse(card) };

        var result = await harness.Finder.ResolveAsync([name], []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(card.Id!), card.Name), Assert.Single(result.Found));
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.FallbackNames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_NamesDifferOnlyInSpacing_KeepsEachCard(bool reversed)
    {
        var wasteLand = Card("Waste Land");
        var wasteland = Card("Wasteland");
        using var harness = new Harness
        {
            Collection = reversed ? CollectionResponse(wasteland, wasteLand) : CollectionResponse(wasteLand, wasteland)
        };

        var result = await harness.Finder.ResolveAsync(["Waste Land", "Wasteland"], []);

        Assert.Collection(result.Found,
            found => Assert.Equal(new CommanderCardChoice(Guid.Parse(wasteLand.Id!), wasteLand.Name), found),
            found => Assert.Equal(new CommanderCardChoice(Guid.Parse(wasteland.Id!), wasteland.Name), found));
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.FallbackNames);
    }

    [Fact]
    public async Task ResolveAsync_FallbackMissingPunctuation_Accepted()
    {
        var card = Card("Smuggler's Copter");
        using var harness = new Harness { Fallback = (_, _) => card };

        var result = await harness.Finder.ResolveAsync(["Smugglers Copter"], []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(card.Id!), card.Name), Assert.Single(result.Found));
        Assert.Empty(result.Rejected);
    }

    [Theory]
    [InlineData("Fire//Ice", "Fire // Ice")]
    [InlineData("SP//dr, Piloted by Peni", "SP//dr, Piloted by Peni")]
    public async Task ResolveAsync_UnspacedSlashes_UsesCollectionMatch(string name, string cardName)
    {
        var card = Card(cardName);
        using var harness = new Harness { Collection = CollectionResponse(card) };

        var result = await harness.Finder.ResolveAsync([name], []);

        Assert.Equal(new CommanderCardChoice(Guid.Parse(card.Id!), cardName), Assert.Single(result.Found));
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.FallbackNames);
    }

    [Theory]
    [InlineData("Fire//Wrong")]
    [InlineData("Fire // Wrong")]
    [InlineData("Fire // Ice // Wrong")]
    public async Task ResolveAsync_WrongBackFace_NotAccepted(string name)
    {
        var card = Card("Fire // Ice");
        using var harness = new Harness { Collection = CollectionResponse(card), Fallback = (_, _) => card };

        var result = await harness.Finder.ResolveAsync([name], []);

        Assert.Empty(result.Found);
        Assert.Equal(new CommanderCardRejection(name, "No card has this name."), Assert.Single(result.Rejected));
        Assert.Equal(name, Assert.Single(harness.FallbackNames));
    }

    [Fact]
    public async Task ResolveAsync_FallbackDifferentCard_NotAccepted()
    {
        using var harness = new Harness { Fallback = (_, _) => Card("Different") };

        var result = await harness.Finder.ResolveAsync(["Missing"], []);

        Assert.Empty(result.Found);
        Assert.Equal(new CommanderCardRejection("Missing", "No card has this name."), Assert.Single(result.Rejected));
        Assert.Equal("Missing", Assert.Single(harness.FallbackNames));
    }

    [Fact]
    public async Task ResolveAsync_TwelveUnknown_TenSearchesThenNotChecked()
    {
        using var harness = new Harness();
        var names = Enumerable.Range(1, 12).Select(index => $"Missing {index}").ToArray();

        var result = await harness.Finder.ResolveAsync(names, []);

        Assert.Empty(result.Found);
        Assert.Equal(names.Take(10), harness.FallbackNames);
        Assert.Equal(names.Take(10).Select(name => new CommanderCardRejection(name, "No card has this name."))
            .Concat(names.Skip(10).Select(name => new CommanderCardRejection(name, "Not checked. Try it again on its own."))),
            result.Rejected);
    }

    [Fact]
    public async Task ResolveAsync_FallbackServerError_Throws()
    {
        var failure = new HttpRequestException("Scryfall error", null, HttpStatusCode.InternalServerError);
        using var harness = new Harness { Fallback = (_, _) => throw failure };

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.ResolveAsync(["Missing"], []));

        Assert.Same(failure, error);
    }

    [Fact]
    public async Task ResolveAsync_CollectionNotFound_TriesSanitizedFallback()
    {
        var card = Card("Álpha // Béta");
        using var harness = new Harness
        {
            Collection = new(new RestRequest("cards/collection", Method.Post))
            {
                StatusCode = HttpStatusCode.NotFound,
                ErrorException = new HttpRequestException()
            },
            Fallback = (_, _) => card
        };

        var result = await harness.Finder.ResolveAsync(["\"Alpha\"\\ // Beta"], []);

        Assert.Equal("Alpha // Beta", Assert.Single(harness.FallbackNames));
        Assert.Equal(card.Name, Assert.Single(result.Found).Name);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public async Task ResolveAsync_InvalidCardId_IsNotFound()
    {
        var invalid = Card("Invalid") with { Id = null };
        using var harness = new Harness { Collection = CollectionResponse(invalid), Fallback = (_, _) => invalid };

        var result = await harness.Finder.ResolveAsync(["Invalid"], []);

        Assert.Empty(result.Found);
        Assert.Equal(new CommanderCardRejection("Invalid", "No card has this name."), Assert.Single(result.Rejected));
    }

    [Fact]
    public async Task Lookup_EmptyInputs_NoRequests()
    {
        using var harness = new Harness();

        Assert.Empty(await harness.Finder.GetColorIdentityAsync([]));
        var result = await harness.Finder.ResolveAsync([" ", ""], []);
        Assert.Empty(result.Found);
        Assert.Empty(result.Rejected);
        Assert.Empty(harness.CollectionRequests);
        Assert.Empty(harness.FallbackNames);
    }

    [Fact]
    public async Task Lookup_CollectionResponseWithoutData_Throws()
    {
        using var harness = new Harness
        {
            Collection = new(new RestRequest("cards/collection", Method.Post)) { StatusCode = HttpStatusCode.OK }
        };

        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.ResolveAsync(["Missing"], []));
        await Assert.ThrowsAsync<HttpRequestException>(() => harness.Finder.GetColorIdentityAsync(["Missing"]));
        Assert.Empty(harness.FallbackNames);
    }

    [Fact]
    public void AddDeckFlowScryfallServices_ResolvesFinder()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddOptions();
        services.AddHttpClient();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowHttpClients();
        services.AddDeckFlowScryfallServices();
        using var provider = services.BuildServiceProvider();

        var finder = Assert.IsType<ScryfallCommanderCardFinder>(provider.GetRequiredService<ICommanderCardFinder>());
        Assert.Same(finder, provider.GetRequiredService<ICommanderCardFinder>());
    }

    private static void AssertSearchRequest(RestRequest request)
    {
        Assert.Equal("cards/search", request.Resource);
        Assert.Equal(Method.Get, request.Method);
        Assert.Equal("name", Parameter(request, "order"));
        Assert.Equal("cards", Parameter(request, "unique"));
        Assert.Equal("false", Parameter(request, "include_extras"));
        Assert.Equal("false", Parameter(request, "include_multilingual"));
    }

    private static string CommanderPoolClauses(IReadOnlyCollection<string> colors)
        => DiscoveryQueryBuilder.CommanderPoolClauses(colors, new EmbeddedCommanderRulesetProvider().Ruleset.BanRuleset);

    private static string Query(RestRequest request) => Parameter(request, "q");

    private static string Parameter(RestRequest request, string name)
        => Assert.IsType<string>(Assert.Single(request.Parameters, parameter => parameter.Name == name).Value);

    private static ScryfallCard Card(string name, IReadOnlyList<string>? colors = null, string? legality = "legal")
        => new(name, null, "Artifact", null, null, null, null, colors ?? [], null, null, null,
            Id: Guid.NewGuid().ToString(), Legalities: legality is null ? null : new Dictionary<string, string> { ["commander"] = legality });

    private static RestResponse<ScryfallSearchResponse> SearchResponse(params ScryfallCard[] cards)
        => new(new RestRequest("cards/search")) { StatusCode = HttpStatusCode.OK, Data = new([.. cards]) };

    private static RestResponse<ScryfallCollectionResponse> CollectionResponse(params ScryfallCard[] cards)
        => new(new RestRequest("cards/collection", Method.Post)) { StatusCode = HttpStatusCode.OK, Data = new([.. cards], null) };

    private static HttpResponseMessage HttpResponse(HttpStatusCode statusCode, string json)
        => new(statusCode) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    private sealed class RecordingPipelineProvider : ResiliencePipelineProvider<string>
    {
        public List<string> Keys { get; } = [];

        public List<(DateTime LastCallUtc, HttpStatusCode StatusCode)> Calls { get; } = [];

        public override ResiliencePipeline<T> GetPipeline<T>(string key)
        {
            Keys.Add(key);
            return new ResiliencePipelineBuilder<T>().AddStrategy(_ => new RecordingStrategy(Calls)).Build();
        }

        public override bool TryGetPipeline<T>(string key, out ResiliencePipeline<T> pipeline)
            => throw new NotSupportedException();

        public override bool TryGetPipeline(string key, out ResiliencePipeline pipeline)
            => throw new NotSupportedException();

        private sealed class RecordingStrategy(List<(DateTime, HttpStatusCode)> calls) : ResilienceStrategy
        {
            protected override async ValueTask<Outcome<TResult>> ExecuteCore<TResult, TState>(
                Func<ResilienceContext, TState, ValueTask<Outcome<TResult>>> callback,
                ResilienceContext context, TState state)
            {
                var lastCallUtc = ScryfallThrottle.GetLastCallUtc(ScryfallEndpoint.Search);
                var outcome = await callback(context, state);
                if (outcome.Result is RestResponse response)
                {
                    calls.Add((lastCallUtc, response.StatusCode));
                }

                return outcome;
            }
        }
    }

    private sealed class Harness : IScryfallCardResolver, IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly MemoryCache _cache;
        private readonly RestClient _restClient;

        public Harness(HttpResponseMessage? httpResponse = null,
            ResiliencePipelineProvider<string>? pipelineProvider = null, MemoryCacheOptions? cacheOptions = null)
        {
            _cache = new MemoryCache(cacheOptions ?? new MemoryCacheOptions());
            _httpClient = new(HttpHandler) { BaseAddress = new Uri("https://api.scryfall.com/") };
            var factory = new FakeScryfallRestClientFactory(_httpClient);
            _restClient = factory.Create();
            if (httpResponse is not null)
            {
                HttpHandler.Enqueue(httpResponse);
            }

            Finder = new ScryfallCommanderCardFinder(
                factory, pipelineProvider ?? new FakeResiliencePipelineProvider(), _cache,
                new EmbeddedCommanderRulesetProvider(), this, _restClient,
                httpResponse is null ? (request, token) =>
                {
                    SearchRequests.Add(request);
                    return Task.FromResult(Search(request, token));
                }
            : null);
        }

        public ICommanderCardFinder Finder { get; }

        public StubHttpMessageHandler HttpHandler { get; } = new();

        public List<RestRequest> SearchRequests { get; } = [];

        public List<RestRequest> CollectionRequests { get; } = [];

        public List<string> FallbackNames { get; } = [];

        public Func<RestRequest, CancellationToken, RestResponse<ScryfallSearchResponse>> Search { get; set; }
            = (_, _) => SearchResponse();

        public RestResponse<ScryfallCollectionResponse> Collection { get; init; } = CollectionResponse();

        public Action<CancellationToken>? OnCollection { get; init; }

        public Func<string, CancellationToken, ScryfallCard?> Fallback { get; init; } = (_, _) => null;

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            CollectionRequests.Add(request);
            OnCollection?.Invoke(cancellationToken);
            return Task.FromResult(Collection);
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            FallbackNames.Add(cardName);
            return Task.FromResult(Fallback(cardName, cancellationToken));
        }

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public void Dispose()
        {
            _restClient.Dispose();
            _cache.Dispose();
            _httpClient.Dispose();
        }
    }
}
