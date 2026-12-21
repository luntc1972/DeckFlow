using System.Net;
using System.Text.Json;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge.Discovery;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class DiscoverToolTests
{
    private const string Local = "tool discover --knowledge-source local --commander \"Kinnan, Bonder Prodigy\" --role ramp";
    private const string Prod = "tool discover --knowledge-source prod --commander \"Kinnan, Bonder Prodigy\" --role ramp";

    [Fact]
    public async Task Discover_CommanderContext_EmitsEnvelopeWithCandidates()
    {
        using var fixture = new DiscoverToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync(Local + " --commander Partner --min-mana-value 1 --max-mana-value 3 --type Creature --oracle-text \"add mana\" --exclude One --exclude Two --play-experience cedh --limit 5"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        var root = json.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal("discover", root.GetProperty("tool").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("packet").ValueKind);
        Assert.Equal("local", root.GetProperty("knowledgeSource").GetString());
        Assert.Contains("test.enabled", root.GetProperty("enabledFlags").EnumerateArray().Select(v => v.GetString()));
        var candidate = Assert.Single(root.GetProperty("data").GetProperty("candidates").EnumerateArray());
        Assert.Equal("legal", candidate.GetProperty("commanderLegality").GetString());
        Assert.Equal(3, candidate.GetProperty("maxCategoryDeckCount").GetInt32());
        Assert.Contains("search warning", root.GetProperty("warnings").EnumerateArray().Select(v => v.GetString()));
        var request = Assert.IsType<CardDiscoveryRequest>(fixture.Request);
        Assert.Equal(new[] { "Kinnan, Bonder Prodigy", "Partner" }, request.CommanderNames);
        Assert.Null(request.DeckSource);
        Assert.Equal("ramp", request.RoleKey);
        Assert.Equal(1d, request.MinManaValue);
        Assert.Equal(3d, request.MaxManaValue);
        Assert.Equal("Creature", request.TypeLine);
        Assert.Equal("add mana", request.OracleText);
        Assert.Equal(new[] { "One", "Two" }, request.Exclude);
        Assert.Equal("cedh", request.PlayExperience);
        Assert.Equal(5, request.Limit);
    }

    [Fact]
    public async Task Discover_DeckStdin_PassesTextAndDefaultLimit()
    {
        using var fixture = new DiscoverToolFixture();
        const string deck = "1 Kinnan, Bonder Prodigy\n1 Llanowar Elves";
        Assert.Equal(0, await fixture.InvokeAsync("tool discover --knowledge-source local --deck - --role ramp", deck));
        var request = Assert.IsType<CardDiscoveryRequest>(fixture.Request);
        Assert.Empty(request.CommanderNames);
        Assert.Equal(deck, request.DeckSource);
        Assert.Equal(10, request.Limit);
    }

    [Fact]
    public async Task Discover_BothContexts_Exit4Input()
    {
        using var fixture = new DiscoverToolFixture { Failure = new CardDiscoveryInputException("Specify either commander names or a deck source, not both.") };
        Assert.Equal(4, await fixture.InvokeAsync(Local + " --deck https://archidekt.com/decks/1"));
        AssertError(fixture, "input", "Specify either commander names or a deck source, not both.");
        Assert.NotNull(fixture.Request);
    }

    [Fact]
    public async Task Discover_NeitherContext_Exit4Input()
    {
        using var fixture = new DiscoverToolFixture { Failure = new CardDiscoveryInputException("Specify commander names or a deck source.") };
        Assert.Equal(4, await fixture.InvokeAsync("tool discover --knowledge-source local --role ramp"));
        AssertError(fixture, "input", "Specify commander names or a deck source.");
        Assert.NotNull(fixture.Request);
    }

    [Fact]
    public async Task Discover_RoleLands_Exit4InputSingleEnvelope()
    {
        using var fixture = new DiscoverToolFixture { Failure = new CardDiscoveryInputException("Unknown discovery role: lands.") };
        Assert.Equal(4, await fixture.InvokeAsync(Local.Replace("ramp", "lands", StringComparison.Ordinal)));
        AssertError(fixture, "input");
        Assert.NotNull(fixture.Request);
    }

    [Fact]
    public async Task Discover_ServiceInputException_Exit4Input()
    {
        using var fixture = new DiscoverToolFixture { Failure = new CardDiscoveryInputException("invalid request") };
        Assert.Equal(4, await fixture.InvokeAsync(Local));
        AssertError(fixture, "input", "invalid request");
    }

    [Fact]
    public async Task Discover_ProviderHttp503_Exit4NotEmptySuccess()
    {
        using var fixture = new DiscoverToolFixture { Failure = new DiscoverySearchException("unavailable", null, HttpStatusCode.ServiceUnavailable) };
        Assert.Equal(4, await fixture.InvokeAsync(Local));
        AssertError(fixture, "tool-error", "Scryfall search failed: HTTP 503");
    }

    [Fact]
    public async Task Discover_DeckLoadHttpFailure_MessageDoesNotNameScryfall()
    {
        using var fixture = new DiscoverToolFixture { Failure = new HttpRequestException("Deck not found", null, HttpStatusCode.NotFound) };
        Assert.Equal(4, await fixture.InvokeAsync(Local));
        AssertError(fixture, "tool-error", "Deck not found");
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.DoesNotContain("Scryfall", json.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Discover_ProviderTransportFailure_ReportsInnerMessage()
    {
        using var fixture = new DiscoverToolFixture
        {
            Failure = new DiscoverySearchException("Search failed", new HttpRequestException("Connection failed"), null)
        };
        Assert.Equal(4, await fixture.InvokeAsync(Local));
        AssertError(fixture, "tool-error", "Scryfall search failed: Connection failed");
    }

    [Fact]
    public async Task Discover_ProviderNoData_Exit4NotEmptySuccess()
    {
        using var fixture = new DiscoverToolFixture { Failure = new DiscoverySearchException("No data", null, null) };
        Assert.Equal(4, await fixture.InvokeAsync(Local));
        AssertError(fixture, "tool-error", "No data");
    }

    [Fact]
    public async Task Discover_EmptyResult_Exit0WithZeroCandidates()
    {
        using var fixture = new DiscoverToolFixture();
        fixture.Result = fixture.Result with { Candidates = [], ScannedCount = 0 };
        Assert.Equal(0, await fixture.InvokeAsync(Local));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
        Assert.Empty(json.RootElement.GetProperty("data").GetProperty("candidates").EnumerateArray());
    }

    [Fact]
    public async Task Discover_ProdHealthTruncationWarning_AppearsInEnvelopeWarnings()
    {
        using var fixture = new DiscoverToolFixture { DuringDiscovery = health => health.RecordWarning("5,000-row category evidence truncated") };
        Assert.Equal(0, await fixture.InvokeAsync(Prod));
        Assert.Equal(1, fixture.PreflightCalls);
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Contains("5,000-row category evidence truncated", json.RootElement.GetProperty("warnings").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public async Task Discover_ProdPreflightFails_Exit3()
    {
        using var fixture = new DiscoverToolFixture { PreflightStatus = HttpStatusCode.NotFound };
        Assert.Equal(3, await fixture.InvokeAsync(Prod));
        AssertError(fixture, "knowledge-unavailable");
        Assert.Null(fixture.Request);
        Assert.Equal(1, fixture.PreflightCalls);
    }

    [Fact]
    public async Task Discover_ProdLatchTrips_Exit3()
    {
        using var fixture = new DiscoverToolFixture { DuringDiscovery = health => health.RecordFailure("reader failed") };
        Assert.Equal(3, await fixture.InvokeAsync(Prod));
        AssertError(fixture, "knowledge-unavailable");
        Assert.NotNull(fixture.Request);
    }

    [Fact]
    public async Task Discover_ReaderThrowsKnowledgeUnavailable_Exit3NotExit4()
    {
        using var fixture = new DiscoverToolFixture { Failure = new CategoryKnowledgeUnavailableException(CategoryKnowledgeUnavailableReason.Unreachable, "offline") };
        Assert.Equal(3, await fixture.InvokeAsync(Prod));
        AssertError(fixture, "knowledge-unavailable");
        Assert.NotNull(fixture.Request);
    }

    [Fact]
    public async Task Discover_Stdout_IsOnlyEnvelope()
    {
        using var fixture = new DiscoverToolFixture();
        Assert.Equal(0, await fixture.InvokeAsync(Local + " --pretty"));
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.Equal("discover", json.RootElement.GetProperty("tool").GetString());
        Assert.Equal("", fixture.Stderr.ToString());
    }

    private static void AssertError(DiscoverToolFixture fixture, string code, string? message = null)
    {
        using var json = JsonDocument.Parse(fixture.Stdout.ToString());
        Assert.False(json.RootElement.GetProperty("ok").GetBoolean());
        var error = json.RootElement.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        if (message is not null)
        {
            Assert.Contains(message, error.GetProperty("message").GetString());
        }
    }
}
