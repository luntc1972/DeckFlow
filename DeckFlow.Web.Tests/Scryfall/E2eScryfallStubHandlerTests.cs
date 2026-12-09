using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall.E2eStub;
using Microsoft.Extensions.Logging;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class E2eScryfallStubHandlerTests
{
    private const string CollectionUrl = "https://api.scryfall.com/cards/collection";
    private readonly FakeLogger<E2eScryfallStubHandler> _logger = new();

    [Theory]
    [InlineData("GET", CollectionUrl)]
    [InlineData("POST", "https://api.scryfall.com/cards/named")]
    public async Task SendAsync_NonPostOrWrongPath_Returns400AndLogsOneError(string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        using var response = await SendAsync(request);
        AssertRejected(response);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"identifiers\":[]}")]
    [InlineData("{\"identifiers\":[{\"id\":\"x\"}]}")]
    public async Task SendAsync_MalformedBody_Returns400AndLogsOneError(string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, CollectionUrl)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var response = await SendAsync(request);
        AssertRejected(response);
    }

    [Fact]
    public async Task SendAsync_UnknownNameAmongKnownNames_Returns400WithoutCardData()
    {
        using var request = CreateRequest("Sol Ring", "Black Lotus");
        using var response = await SendAsync(request);
        AssertRejected(response);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(document.RootElement.TryGetProperty("data", out _));
        Assert.Contains("Black Lotus", Assert.Single(_logger.Entries).Message);
    }

    [Fact]
    public async Task SendAsync_KnownNames_ReturnsFixtureCardsInRequestOrder()
    {
        using var request = CreateRequest("counterspell", "Sol Ring");
        using var response = await SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "Counterspell", "Sol Ring" },
            document.RootElement.GetProperty("data").EnumerateArray().Select(card => card.GetProperty("name").GetString()));
        Assert.Equal(JsonValueKind.Array, document.RootElement.GetProperty("not_found").ValueKind);
        Assert.Equal(0, document.RootElement.GetProperty("not_found").GetArrayLength());
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level is LogLevel.Error or LogLevel.Warning);
    }

    [Fact]
    public async Task ExecuteAsync_KnownNamesThroughRestClient_DeserializesCollectionResponse()
    {
        using var handler = new E2eScryfallStubHandler(_logger);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.scryfall.com/") };
        using var restClient = new RestClient(httpClient);
        var request = new RestRequest("cards/collection", Method.Post)
            .AddJsonBody(new { identifiers = new[] { new { name = "Mana Crypt" }, new { name = "Mountain" } } });
        var response = await restClient.ExecuteAsync<ScryfallCollectionResponse>(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Data);
        Assert.Equal(2, response.Data.Data.Count);
        Assert.NotNull(response.Data.NotFound);
        Assert.Empty(response.Data.NotFound);
    }

    private static HttpRequestMessage CreateRequest(params string[] names) =>
        new(HttpMethod.Post, CollectionUrl)
        {
            Content = JsonContent.Create(new { identifiers = names.Select(name => new { name }).ToArray() })
        };

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        using var invoker = new HttpMessageInvoker(new E2eScryfallStubHandler(_logger));
        return await invoker.SendAsync(request, CancellationToken.None);
    }

    private void AssertRejected(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.StartsWith("E2E Scryfall stub rejected", entry.Message);
    }
}
