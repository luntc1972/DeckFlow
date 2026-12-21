using System.Net;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge.Discovery;
using DeckFlow.Web.Services;
using DeckFlow.Web.Tests.TestDoubles;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Discovery;

public sealed class ScryfallCardDiscoveryProviderTests
{
    private static readonly DiscoveryQuery Query = new(["U"], null, null, null, null, null);

    [Fact]
    public async Task SearchAsync_404_ReturnsEmptyNotTruncated()
    {
        var result = await Provider(_ => Response(HttpStatusCode.NotFound)).SearchAsync(Query);
        Assert.Empty(result.Cards);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task SearchAsync_Final429_Throws()
    {
        var exception = await Assert.ThrowsAsync<DiscoverySearchException>(() =>
            Provider(_ => Response(HttpStatusCode.TooManyRequests)).SearchAsync(Query));
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
    }

    [Fact]
    public async Task SearchAsync_503_Throws()
    {
        var exception = await Assert.ThrowsAsync<DiscoverySearchException>(() =>
            Provider(_ => Response(HttpStatusCode.ServiceUnavailable)).SearchAsync(Query));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
    }

    [Fact]
    public async Task SearchAsync_200WithNullData_Throws()
    {
        var exception = await Assert.ThrowsAsync<DiscoverySearchException>(() =>
            Provider(_ => Response(HttpStatusCode.OK)).SearchAsync(Query));
        Assert.Equal("Scryfall search returned no data.", exception.Message);
    }

    [Fact]
    public async Task SearchAsync_TransportFailure_ThrowsDiscoverySearchException()
    {
        var inner = new HttpRequestException("Connection failed.");
        var response = Response(default);
        response.ErrorException = inner;
        response.ResponseStatus = ResponseStatus.Error;
        var exception = await Assert.ThrowsAsync<DiscoverySearchException>(() =>
            Provider(_ => response).SearchAsync(Query));
        Assert.Same(inner, exception.InnerException);
        Assert.Null(exception.StatusCode);
        Assert.Contains(inner.Message, exception.Message);
        Assert.DoesNotContain("HTTP 0", exception.Message);
    }

    [Fact]
    public async Task SearchAsync_ExecutorThrows_Propagates()
    {
        var expected = new TimeoutException();
        var actual = await Assert.ThrowsAsync<TimeoutException>(() =>
            Provider(_ => throw expected).SearchAsync(Query));
        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task SearchAsync_HasMoreBeyondCap_StopsAtMaxPagesAndFlagsTruncated()
    {
        var requests = new List<RestRequest>();
        var pages = new Queue<ScryfallSearchResponse>([
            new([Card("First")], true, "https://api.scryfall.com/cards/search?page=2"),
            new([Card("Second")], true, "https://api.scryfall.com/cards/search?page=3"),
            new([Card("Third")])
        ]);
        var result = await Provider(request =>
        {
            requests.Add(request);
            return Response(HttpStatusCode.OK, pages.Dequeue());
        }).SearchAsync(Query);

        Assert.Equal(2, requests.Count);
        Assert.Equal("https://api.scryfall.com/cards/search", requests[1].Resource);
        Assert.Contains(requests[1].Parameters, p => p.Name == "page" && Equals(p.Value, "2"));
        Assert.Equal(new[] { "First", "Second" }, result.Cards.Select(card => card.Name));
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task SearchAsync_SendsEdhrecOrderAndUniqueCards()
    {
        var result = await Provider(request =>
        {
            Assert.Equal("cards/search", request.Resource);
            Assert.Contains(request.Parameters, p => p.Name == "order" && Equals(p.Value, "edhrec"));
            Assert.Contains(request.Parameters, p => p.Name == "unique" && Equals(p.Value, "cards"));
            Assert.Contains(request.Parameters, p => p.Name == "include_extras" && Equals(p.Value, "false"));
            Assert.Contains(request.Parameters, p => p.Name == "include_multilingual" && Equals(p.Value, "false"));
            Assert.Contains(request.Parameters, p => p.Name == "q" && Equals(p.Value, DiscoveryQueryBuilder.Build(Query, CommanderRuleset.LoadEmbedded().BanRuleset)));
            return Response(HttpStatusCode.OK, new([Card("First")]));
        }).SearchAsync(Query);
        Assert.Single(result.Cards);
        Assert.False(result.Truncated);
        Assert.Equal(DiscoveryQueryBuilder.Build(Query, CommanderRuleset.LoadEmbedded().BanRuleset), result.ScryfallQuery);
    }

    [Fact]
    public async Task SearchAsync_InjectedBanRuleset_UsesItsUnbanOverrides()
    {
        var banJson = TestCommanderRulesets.CreateBanJson("discovery-test", unbanOverrides: ["Test Upstream Ban"]);
        var rulesetProvider = TestCommanderRulesetProvider.LoadWithBanJson(banJson);
        var result = await Provider(request =>
        {
            var query = Assert.IsType<string>(Assert.Single(request.Parameters, p => p.Name == "q").Value);
            Assert.Contains("""(legal:commander or !"Test Upstream Ban")""", query, StringComparison.Ordinal);
            return Response(HttpStatusCode.OK, new([Card("First")]));
        }, rulesetProvider).SearchAsync(Query);

        Assert.Contains("""(legal:commander or !"Test Upstream Ban")""", result.ScryfallQuery, StringComparison.Ordinal);
        Assert.DoesNotContain("Griselbrand", result.ScryfallQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchAsync_HasMoreWithEmptyNextPage_ThrowsInvalidOperationException()
    {
        int calls = 0;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Provider(_ =>
        {
            calls++;
            return Response(HttpStatusCode.OK, new([Card("First")], true, ""));
        }).SearchAsync(Query));
        Assert.Equal("Scryfall search returned no next page.", exception.Message);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task SearchAsync_404OnSecondPage_ThrowsDiscoverySearchException()
    {
        var requests = new List<RestRequest>();
        var exception = await Assert.ThrowsAsync<DiscoverySearchException>(() => Provider(request =>
        {
            requests.Add(request);
            return requests.Count == 1
                ? Response(HttpStatusCode.OK, new([Card("First")], true, "https://api.scryfall.com/cards/search?page=2"))
                : Response(HttpStatusCode.NotFound);
        }).SearchAsync(Query));
        Assert.Equal(2, requests.Count);
        Assert.Equal("https://api.scryfall.com/cards/search", requests[1].Resource);
        Assert.Contains(requests[1].Parameters, parameter => parameter.Name == "page" && Equals(parameter.Value, "2"));
        Assert.Equal(HttpStatusCode.NotFound, exception.StatusCode);
        Assert.Equal("Scryfall search returned HTTP 404.", exception.Message);
    }

    private static ScryfallCardDiscoveryProvider Provider(
        Func<RestRequest, RestResponse<ScryfallSearchResponse>> execute,
        ICommanderRulesetProvider? rulesetProvider = null)
        => new(
            new FakeScryfallRestClientFactory(new HttpClient { BaseAddress = new Uri("https://api.scryfall.com/") }),
            new FakeResiliencePipelineProvider(),
            rulesetProvider ?? new EmbeddedCommanderRulesetProvider(),
            executeAsyncOverride: (request, _) => Task.FromResult(execute(request)));

    private static RestResponse<ScryfallSearchResponse> Response(HttpStatusCode status, ScryfallSearchResponse? data = null)
        => new(new RestRequest("cards/search")) { StatusCode = status, Data = data };

    private static ScryfallCard Card(string name)
        => new(name, null, "Creature", null, null, null, null, null, null, null, null);
}
