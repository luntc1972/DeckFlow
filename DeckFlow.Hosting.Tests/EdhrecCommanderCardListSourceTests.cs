using System.Net;
using System.Text.Json;
using DeckFlow.Hosting.Http;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Edhrec;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Exercises commander card lists through the registered services and a fake transport.</summary>
[Collection("CategoryKnowledgeStoreTests")]
public sealed class EdhrecCommanderCardListSourceTests
{
    private const string Commander = "Atraxa, Praetors' Voice";
    private const string UnfilteredPath = "/pages/commanders/atraxa-praetors-voice.json";
    private const string BracketPath = "/pages/commanders/atraxa-praetors-voice/core.json";

    /// <summary>Checks bracket entries and headers in their original page order.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketHasCards_ReturnsBracketEntriesInPageOrder()
    {
        using var handler = new RecordingHandler(Response(Page(
            List("New Cards", new { name = "Zebra" }, new { name = "Ant" }),
            List("Top Cards", new { name = "Bee" }))));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander], "core");

        Assert.True(result.Succeeded);
        Assert.Equal("core", result.Page);
        Assert.Null(result.FallbackReason);
        Assert.Equal(
            new[] { ("Zebra", "New Cards"), ("Ant", "New Cards"), ("Bee", "Top Cards") },
            result.Entries.Select(entry => (entry.CardName, entry.ListHeader)));
        Assert.Equal(new[] { BracketPath }, handler.Paths);
    }

    /// <summary>Checks the fallback after a bracket page returns HTTP 404.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketReturnsNotFound_FallsBackWithFailureReason()
    {
        using var handler = new RecordingHandler(Response("missing", HttpStatusCode.NotFound), Response(CardPage("Fallback")));

        await AssertFallbackAsync(handler, "bracket page failed");
    }

    /// <summary>Checks the fallback after a successful bracket page has no cards.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketHasNoCards_FallsBackWithEmptyReason()
    {
        using var handler = new RecordingHandler(Response(Page(List("Top Cards"))), Response(CardPage("Fallback")));

        await AssertFallbackAsync(handler, "bracket page had no cards");
    }

    /// <summary>Checks that HTTP 503 consumes one attempt before the unfiltered fallback.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketReturnsServiceUnavailable_FallsBackWithoutRetry()
    {
        using var handler = new RecordingHandler(Response("offline", HttpStatusCode.ServiceUnavailable), Response(CardPage("Fallback")));

        await AssertFallbackAsync(handler, "bracket page failed");
    }

    /// <summary>Checks that a run without a bracket fetches the unfiltered page directly.</summary>
    [Fact]
    public async Task GetCardListsAsync_NoBracket_RequestsOnlyUnfilteredPage()
    {
        using var handler = new RecordingHandler(Response(CardPage("Unfiltered card")));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander]);

        Assert.True(result.Succeeded);
        Assert.Equal("unfiltered", result.Page);
        Assert.Null(result.FallbackReason);
        Assert.Equal("Unfiltered card", Assert.Single(result.Entries).CardName);
        Assert.Equal(new[] { UnfilteredPath }, handler.Paths);
    }

    /// <summary>Checks that failure of both pages yields an unavailable result.</summary>
    [Fact]
    public async Task GetCardListsAsync_BothPagesFail_ReturnsUnavailable()
    {
        using var handler = new RecordingHandler(
            Response("missing", HttpStatusCode.NotFound), Response("offline", HttpStatusCode.ServiceUnavailable));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander], "core");

        Assert.False(result.Succeeded);
        Assert.Null(result.Page);
        Assert.Empty(result.Entries);
        Assert.Equal(new[] { BracketPath, UnfilteredPath }, handler.Paths);
    }

    /// <summary>Checks that an invalid commander slug never reaches the transport.</summary>
    [Fact]
    public async Task GetCardListsAsync_InvalidCommanderSlug_MakesNoRequests()
    {
        using var handler = new RecordingHandler();
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync(["☠"], "core");

        Assert.False(result.Succeeded);
        Assert.Empty(handler.Paths);
    }

    /// <summary>Checks that a card listed twice retains both entries and their headers.</summary>
    [Fact]
    public async Task GetCardListsAsync_CardAppearsInTwoLists_KeepsBothHeaders()
    {
        using var handler = new RecordingHandler(Response(Page(
            List("New Cards", new { name = "Sol Ring" }),
            List("Top Cards", new { name = "Sol Ring" }))));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander]);

        Assert.Equal(
            new[] { ("Sol Ring", "New Cards"), ("Sol Ring", "Top Cards") },
            result.Entries.Select(entry => (entry.CardName, entry.ListHeader)));
    }

    /// <summary>Checks that an oversized unfiltered response is unavailable.</summary>
    [Fact]
    public async Task GetCardListsAsync_UnfilteredPageExceedsCap_ReturnsUnavailable()
    {
        using var handler = new RecordingHandler(Response(OversizedPage()));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander]);

        Assert.False(result.Succeeded);
        Assert.Empty(result.Entries);
        Assert.Equal(new[] { UnfilteredPath }, handler.Paths);
    }

    /// <summary>Checks the fallback after an oversized bracket response.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketPageExceedsCap_FallsBackWithFailureReason()
    {
        using var handler = new RecordingHandler(Response(OversizedPage()), Response(CardPage("Fallback")));

        await AssertFallbackAsync(handler, "bracket page failed");
    }

    /// <summary>Checks that an upstream bracket timeout triggers the unfiltered fallback.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketPageTimesOut_FallsBackWithFailureReason()
    {
        using var handler = new RecordingHandler(Response(CardPage("Fallback")))
        {
            TimeoutOnFirstSend = true
        };

        await AssertFallbackAsync(handler, "bracket page failed");
    }

    /// <summary>Checks that an upstream unfiltered timeout yields an unavailable result.</summary>
    [Fact]
    public async Task GetCardListsAsync_UnfilteredPageTimesOut_ReturnsUnavailable()
    {
        using var handler = new RecordingHandler { TimeoutOnFirstSend = true };
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander]);

        Assert.False(result.Succeeded);
        Assert.Null(result.Page);
        Assert.Empty(result.Entries);
        Assert.Equal("unfiltered page failed", result.UnavailableReason);
        Assert.Equal(new[] { UnfilteredPath }, handler.Paths);
    }

    /// <summary>Checks that caller cancellation during the request propagates.</summary>
    [Fact]
    public async Task GetCardListsAsync_CancelledDuringFetch_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new RecordingHandler
        {
            CancelDuringSend = cancellation
        };
        using var services = CreateServices(handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Source(services).GetCardListsAsync([Commander], "core", cancellation.Token));

        Assert.Equal(new[] { BracketPath }, handler.Paths);
    }

    /// <summary>Checks that the source makes a transport request and leaves the seeded cache intact.</summary>
    [Fact]
    public async Task GetCardListsAsync_ConflictingThemeCache_UsesTransportWithoutChangingCache()
    {
        using var handler = new RecordingHandler(Response(CardPage("Transport card")));
        using var services = CreateServices(handler);
        var dataDirectory = Directory.CreateTempSubdirectory();
        string? previousDataDirectory = Environment.GetEnvironmentVariable("MTG_DATA_DIR");
        try
        {
            Environment.SetEnvironmentVariable("MTG_DATA_DIR", dataDirectory.FullName);
            var cacheDirectory = dataDirectory.CreateSubdirectory("edhrec-themes");
            string path = Path.Combine(cacheDirectory.FullName, "atraxa-praetors-voice.json");
            byte[] seeded = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Body = CardPage("Cached card"),
                ETag = "cached",
                WrittenAtUtc = DateTimeOffset.UtcNow
            });
            await File.WriteAllBytesAsync(path, seeded);

            var result = await Source(services).GetCardListsAsync([Commander]);

            Assert.Equal("Transport card", Assert.Single(result.Entries).CardName);
            Assert.Equal(new[] { UnfilteredPath }, handler.Paths);
            Assert.Equal(seeded, await File.ReadAllBytesAsync(path));
            Assert.Equal(path, Assert.Single(dataDirectory.EnumerateFiles("*", SearchOption.AllDirectories)).FullName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MTG_DATA_DIR", previousDataDirectory);
            dataDirectory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that entry names, headers, counts, lift, and synergy survive parsing.</summary>
    [Fact]
    public async Task GetCardListsAsync_AllMetricsPresent_ReturnsAllEntryFields()
    {
        using var handler = new RecordingHandler(Response(Page(List("Top Cards",
            new { name = "Sol Ring", inclusion = 24, potential_decks = 30, lift = 1.5, synergy = -0.05 }))));
        using var services = CreateServices(handler);

        var entry = Assert.Single((await Source(services).GetCardListsAsync([Commander])).Entries);

        Assert.Equal("Sol Ring", entry.CardName);
        Assert.Equal("Top Cards", entry.ListHeader);
        Assert.Equal(24, entry.Decks);
        Assert.Equal(30, entry.PotentialDecks);
        Assert.Equal(1.5, entry.Lift);
        Assert.Equal(-0.05, entry.Synergy);
    }

    /// <summary>Checks that absence of synergy leaves its value null.</summary>
    [Fact]
    public async Task GetCardListsAsync_SynergyMissing_ReturnsNullSynergy()
    {
        using var handler = new RecordingHandler(Response(Page(List("Top Cards", new { name = "Sol Ring", lift = 1.5 }))));
        using var services = CreateServices(handler);

        var entry = Assert.Single((await Source(services).GetCardListsAsync([Commander])).Entries);

        Assert.Null(entry.Synergy);
        Assert.Equal(1.5, entry.Lift);
    }

    /// <summary>Checks that absence of lift leaves its value null.</summary>
    [Fact]
    public async Task GetCardListsAsync_LiftMissing_ReturnsNullLift()
    {
        using var handler = new RecordingHandler(Response(Page(List("Top Cards", new { name = "Sol Ring", synergy = -0.05 }))));
        using var services = CreateServices(handler);

        var entry = Assert.Single((await Source(services).GetCardListsAsync([Commander])).Entries);

        Assert.Null(entry.Lift);
        Assert.Equal(-0.05, entry.Synergy);
    }

    /// <summary>Checks that a reported zero potential deck count survives parsing.</summary>
    [Fact]
    public async Task GetCardListsAsync_PotentialDecksZero_PreservesZero()
    {
        using var handler = new RecordingHandler(Response(Page(List("Top Cards", new { name = "Sol Ring", potential_decks = 0 }))));
        using var services = CreateServices(handler);

        var entry = Assert.Single((await Source(services).GetCardListsAsync([Commander])).Entries);

        Assert.Equal(0, entry.PotentialDecks);
    }

    /// <summary>Checks that absence of a potential deck count leaves its value null.</summary>
    [Fact]
    public async Task GetCardListsAsync_PotentialDecksMissing_ReturnsNullPotentialDecks()
    {
        using var handler = new RecordingHandler(Response(CardPage("Sol Ring")));
        using var services = CreateServices(handler);

        var entry = Assert.Single((await Source(services).GetCardListsAsync([Commander])).Entries);

        Assert.Null(entry.PotentialDecks);
    }

    /// <summary>Checks the fallback after a bracket response contains malformed JSON.</summary>
    [Fact]
    public async Task GetCardListsAsync_BracketResponseIsUnparsable_FallsBackWithFailureReason()
    {
        using var handler = new RecordingHandler(Response("{"), Response(CardPage("Fallback")));

        await AssertFallbackAsync(handler, "bracket page failed");
    }

    /// <summary>Checks that an unsupported bracket slug selects the unfiltered page.</summary>
    [Fact]
    public async Task GetCardListsAsync_UnsupportedBracket_RequestsOnlyUnfilteredPage()
    {
        using var handler = new RecordingHandler(Response(CardPage("Unfiltered card")));
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander], "../core");

        Assert.True(result.Succeeded);
        Assert.Equal("unfiltered", result.Page);
        Assert.Null(result.FallbackReason);
        Assert.Equal(new[] { UnfilteredPath }, handler.Paths);
    }

    /// <summary>Checks that a multi-commander run is unavailable without any HTTP attempts.</summary>
    [Fact]
    public async Task GetCardListsAsync_MultipleCommanders_ReturnsUnavailableWithoutFetching()
    {
        using var handler = new RecordingHandler();
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander, "Sol Ring"], "core");

        Assert.False(result.Succeeded);
        Assert.Equal("multi-commander runs are not supported", result.UnavailableReason);
        Assert.Empty(handler.Paths);
    }

    /// <summary>Checks the mapping from sealed bracket numbers to EDHREC slugs.</summary>
    /// <param name="bracket">The sealed bracket number to map.</param>
    /// <param name="expected">The expected slug, or null for the unfiltered page.</param>
    [Theory]
    [InlineData(1, "exhibition")]
    [InlineData(2, "core")]
    [InlineData(3, "upgraded")]
    [InlineData(4, "optimized")]
    [InlineData(5, "cedh")]
    [InlineData(0, null)]
    [InlineData(6, null)]
    [InlineData(null, null)]
    public void GetBracketSlug_SealedBracket_ReturnsSupportedSlugOrNull(int? bracket, string? expected)
    {
        Assert.Equal(expected, EdhrecCommanderCardListSource.GetBracketSlug(bracket));
    }

    private static async Task AssertFallbackAsync(RecordingHandler handler, string reason)
    {
        using var services = CreateServices(handler);

        var result = await Source(services).GetCardListsAsync([Commander], "core");

        Assert.True(result.Succeeded);
        Assert.Equal("unfiltered", result.Page);
        Assert.Equal(reason, result.FallbackReason);
        Assert.Equal("Fallback", Assert.Single(result.Entries).CardName);
        Assert.Equal(new[] { BracketPath, UnfilteredPath }, handler.Paths);
    }

    private static ServiceProvider CreateServices(RecordingHandler handler)
    {
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        services.AddDeckFlowHttpClients();
        services.AddHttpClient("edhrec").ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddDeckFlowToolServices(AppContext.BaseDirectory);
        return services.BuildServiceProvider();
    }

    private static IEdhrecCommanderCardListSource Source(ServiceProvider services) =>
        services.GetRequiredService<IEdhrecCommanderCardListSource>();

    private static string CardPage(string name) => Page(List("Top Cards", new { name }));

    private static string OversizedPage() => CardPage(new string('x', HttpClientServiceCollectionExtensions.EdhrecMaxResponseBytes));

    private static object List(string header, params object[] cardviews) => new { header, cardviews };

    private static string Page(params object[] lists) =>
        JsonSerializer.Serialize(new { container = new { json_dict = new { cardlists = lists } } });

    private static HttpResponseMessage Response(string body, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(body) };

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        public List<string> Paths { get; } = [];

        public CancellationTokenSource? CancelDuringSend { get; init; }

        /// <summary>Faults the first request with an upstream timeout.</summary>
        public bool TimeoutOnFirstSend { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            CancelDuringSend?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            if (TimeoutOnFirstSend && Paths.Count == 1)
            {
                return Task.FromException<HttpResponseMessage>(new TaskCanceledException("The upstream request timed out."));
            }

            return Task.FromResult(_responses.Dequeue());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                while (_responses.TryDequeue(out var response))
                {
                    response.Dispose();
                }
            }

            base.Dispose(disposing);
        }
    }
}
