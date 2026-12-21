using System.Net;
using System.Text.Json.Nodes;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using RestSharp;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Regression locks for <see cref="ArchidektApiDeckImporter"/> using captured API fixtures.
/// </summary>
[Collection(ArchidektThrottleCollection.Name)]
public sealed class ArchidektApiDeckImporterTests : IDisposable
{
    private readonly RecordingClock _clock = new();

    public ArchidektApiDeckImporterTests()
    {
        ArchidektThrottle.ResetForTests();
        ArchidektThrottle.ConfigureForTests(_clock.UtcNow, _clock.DelayAsync);
    }

    public void Dispose()
    {
        ArchidektThrottle.ResetForTests();
    }

    [Theory]
    [InlineData("{\"name\":\"My Deck\"}", "My Deck")]
    [InlineData("{\"name\":\"   \"}", null)]
    [InlineData("{}", null)]
    public async Task ImportWithMetadataAsync_DeckName_ReturnsOptionalName(string json, string? expected)
    {
        var importer = CreateImporterReturningJson(json);
        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/123");
        Assert.Equal(expected, result.DeckName);
    }

    [Theory]
    [InlineData("{\"name\":\"  My Deck  \"}", "  My Deck  ")]
    [InlineData("{\"name\":\"   \"}", null)]
    [InlineData("{\"name\":123}", null)]
    [InlineData("{}", null)]
    public async Task ImportWithMetadataAsync_RootDeckName_PreservesNonblankStringOnly(string json, string? expected)
    {
        var importer = CreateImporterReturningJson(json);
        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/123");
        Assert.Equal(expected, result.DeckName);
    }

    [Fact]
    public async Task ImportAsync_BackgroundFixture_RoutesBackgroundCardToCommanderBoard()
    {
        var importer = CreateImporterReturningFixture("archidekt-background-companion.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        var backgroundEntry = Assert.Single(entries, entry => entry.Name == "Passionate Archaeologist");
        Assert.Equal("commander", backgroundEntry.Board);
        Assert.Null(backgroundEntry.Category);
    }

    [Fact]
    public async Task ImportAsync_BackgroundFixture_PreservesExistingEntryOutput()
    {
        var importer = CreateImporterReturningFixture("archidekt-background-companion.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(79, entries.Count);
        Assert.Equal(2, entries.Count(entry => entry.Board == "commander"));
        Assert.DoesNotContain(entries, entry => string.Equals(entry.Category, "Companion", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ImportAsync_ExcludedCategoryFixture_RoutesExcludedCardsToMaybeboard()
    {
        var importer = CreateImporterReturningFixture("archidekt-includedindeck.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal("commander", Assert.Single(entries, entry => entry.Name == "Etali, Primal Conqueror // Etali, Primal Sickness").Board);
        Assert.Equal("mainboard", Assert.Single(entries, entry => entry.CollectorNumber == "236").Board);
        Assert.Equal("maybeboard", Assert.Single(entries, entry => entry.CollectorNumber == "361").Board);
        Assert.Equal("mainboard", Assert.Single(entries, entry => entry.Name == "Sol Ring").Board);
        Assert.Equal("maybeboard", Assert.Single(entries, entry => entry.Name == "Cavern of Souls").Board);
    }

    [Fact]
    public async Task ImportAsync_PreservesLiteralCommaLabelsAndSyntheticMaybeboard()
    {
        var fixture = JsonNode.Parse(ReadFixture("archidekt-includedindeck.json"))!;
        var cards = fixture["cards"]!.AsArray();
        cards.Single(card => card!["card"]!["oracleCard"]!["name"]!.GetValue<string>() == "Sol Ring")!["categories"] =
            new JsonArray("Tokens, Copy", "Ramp");
        cards.Single(card => card!["card"]!["oracleCard"]!["name"]!.GetValue<string>() == "Cavern of Souls")!["categories"] =
            new JsonArray("Maybeboard");
        var importer = CreateImporterReturningJson(fixture.ToJsonString());

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        var solRing = Assert.Single(entries, entry => entry.Name == "Sol Ring");
        Assert.Equal("Tokens, Copy,Ramp", solRing.Category);
        Assert.Equal(new[] { "Tokens, Copy", "Ramp" }, Assert.IsAssignableFrom<IReadOnlyList<string>>(solRing.CategoryLabels));
        var maybeboard = Assert.Single(entries, entry => entry.Name == "Cavern of Souls");
        Assert.Equal("maybeboard", maybeboard.Board);
        Assert.Equal("Maybeboard", maybeboard.Category);
        Assert.Equal(new[] { "Maybeboard" }, Assert.IsAssignableFrom<IReadOnlyList<string>>(maybeboard.CategoryLabels));
        var untagged = Assert.Single(entries, entry => entry.CollectorNumber == "298");
        Assert.Null(untagged.Category);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<string>>(untagged.CategoryLabels));
        Assert.Equal(("Cavern of Souls", "Maybeboard", "maybeboard", 1, 1),
            Assert.Single(DeckCategoryCacheWriter.BuildCanonicalBatch([maybeboard]).Observations));
        Assert.Equal(DeckCategoryCacheWriter.ComputeCanonicalHash([maybeboard with { CategoryLabels = null }]),
            DeckCategoryCacheWriter.ComputeCanonicalHash([maybeboard]));
    }

    [Fact]
    public async Task ImportAsync_ExcludedCategoryFixture_KeepsAllEntries()
    {
        var importer = CreateImporterReturningFixture("archidekt-includedindeck.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(7, entries.Count);
    }

    [Theory]
    [InlineData("Krenko, Mob Boss", false)]
    [InlineData("Sol Ring", false)]
    [InlineData("_____ Goblin", false)]
    [InlineData("Goblin", true)]
    [InlineData("Monster // Virtuous", true)]
    [InlineData("Sol Ring // Sol Ring", true)]
    [InlineData("Treasure", true)]
    [InlineData("Cavern of Souls", false)]
    public async Task ImportAsync_TokenFixture_MarksTokensEmblemsAndArtSeries(string name, bool isToken)
    {
        var importer = CreateImporterReturningFixture("archidekt-tokens.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(isToken, Assert.Single(entries, entry => entry.Name == name).IsNonDeckCard);
    }

    [Fact]
    public async Task ImportAsync_TokenFixture_KeepsAllEntriesWithCurrentBoards()
    {
        var importer = CreateImporterReturningFixture("archidekt-tokens.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        (string Name, string Board)[] expected =
        [
            ("Krenko, Mob Boss", "commander"),
            ("Sol Ring", "mainboard"),
            ("_____ Goblin", "mainboard"),
            ("Goblin", "maybeboard"),
            ("Monster // Virtuous", "maybeboard"),
            ("Sol Ring // Sol Ring", "maybeboard"),
            ("Treasure", "mainboard"),
            ("Cavern of Souls", "maybeboard"),
        ];
        Assert.Equal(expected.Length, entries.Count);
        foreach (var (name, board) in expected)
        {
            Assert.Equal(board, Assert.Single(entries, entry => entry.Name == name).Board);
        }
    }

    [Fact]
    public async Task ImportAsync_MissingLayoutAndTypes_IsNotToken()
    {
        var importer = CreateImporterReturningFixture("archidekt-includedindeck.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.False(entry.IsNonDeckCard));
    }

    [Fact]
    public async Task ImportAsync_SideboardCategory_RoutesCardToSideboard()
    {
        var importer = CreateImporterReturningJson(ReadFixture("archidekt-includedindeck.json")
            .Replace("\"Maybeboard\"", "\"Sideboard\"", StringComparison.Ordinal));

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal("sideboard", Assert.Single(entries, entry => entry.Name == "Cavern of Souls").Board);
    }

    [Fact]
    public async Task ImportAsync_ExcludedCategoryFixture_CommanderOutranksExcludedCategory()
    {
        var importer = CreateImporterReturningFixture("archidekt-includedindeck.json");

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        // Guards precedence regression: excluded user category must not demote a commander, because that would drop the validated deck count and make ValidateCommanderDeckSize throw.
        Assert.Equal("commander", Assert.Single(entries, entry => entry.Name == "Tevesh Szat, Doom of Fools").Board);
    }

    [Fact]
    public async Task ImportAsync_ExcludedCategoryFixture_UnknownCategoryDoesNotExclude()
    {
        var importer = CreateImporterReturningFixture("archidekt-includedindeck.json");

        var entry = Assert.Single(await importer.ImportAsync("https://archidekt.com/decks/3674983"), entry => entry.Name == "Ancient Tomb");

        Assert.Equal("mainboard", entry.Board);
        Assert.Equal("_Swap In II", entry.Category);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_BackgroundFixture_ReturnsSameEntriesAndParsesMetadata()
    {
        var importer = CreateImporterReturningFixture("archidekt-background-companion.json");

        var expectedEntries = await importer.ImportAsync("https://archidekt.com/decks/3674983");
        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(expectedEntries.Count, result.Entries.Count);
        Assert.Equal(expectedEntries.Select(entry => entry.Name), result.Entries.Select(entry => entry.Name));
        Assert.NotNull(result.Metadata);
        Assert.Equal(3, result.Metadata!.DeckFormat);
        Assert.False(result.Metadata.Theorycrafted);
        Assert.Equal(DateTimeOffset.Parse("2022-12-13T12:45:24.123628Z"), result.Metadata.CreatedUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-02-07T15:08:08.436920Z"), result.Metadata.UpdatedUtc);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("\"3\"", 3)]
    [InlineData("null", null)]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    [InlineData("\"abc\"", null)]
    [InlineData("3.5", null)]
    [InlineData("1e999", null)]
    public async Task ImportWithMetadataAsync_EdhBracketVariants_ParsesToNullableIntWithoutThrowing(string rawJsonValue, int? expected)
    {
        var importer = CreateImporterReturningJson(FixtureWithEdhBracket(rawJsonValue));

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(expected, result.Metadata!.EdhBracket);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_EdhBracketMissing_ParsesToNull()
    {
        var importer = CreateImporterReturningJson(FixtureWithoutEdhBracket());

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Null(result.Metadata!.EdhBracket);
    }

    [Theory]
    [InlineData("3", 3)]
    [InlineData("\"3\"", 3)]
    [InlineData("null", null)]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    [InlineData("\"abc\"", null)]
    [InlineData("3.5", null)]
    [InlineData("1e999", null)]
    public async Task ImportWithMetadataAsync_DeckFormatVariants_ParsesToNullableIntWithoutThrowing(string rawJsonValue, int? expected)
    {
        var importer = CreateImporterReturningJson(FixtureWithDeckFormat(rawJsonValue));

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(expected, result.Metadata!.DeckFormat);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_DeckFormatMissing_ParsesToNull()
    {
        var importer = CreateImporterReturningJson(FixtureWithoutDeckFormat());

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Null(result.Metadata!.DeckFormat);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("\"true\"", true)]
    [InlineData("\"false\"", false)]
    [InlineData("null", null)]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    [InlineData("\"abc\"", null)]
    [InlineData("1", null)]
    public async Task ImportWithMetadataAsync_TheorycraftedVariants_ParsesToNullableBoolWithoutThrowing(string rawJsonValue, bool? expected)
    {
        var importer = CreateImporterReturningJson(FixtureWithTheorycrafted(rawJsonValue));

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(expected, result.Metadata!.Theorycrafted);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_TheorycraftedMissing_ParsesToNull()
    {
        var importer = CreateImporterReturningJson(FixtureWithoutTheorycrafted());

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Null(result.Metadata!.Theorycrafted);
    }

    [Theory]
    [InlineData("\"2022-12-13T12:45:24.123628Z\"", true)]
    [InlineData("\"not-a-date\"", false)]
    [InlineData("123", false)]
    [InlineData("{}", false)]
    [InlineData("null", false)]
    public async Task ImportWithMetadataAsync_CreatedAtVariants_ParsesToNullableTimestampWithoutThrowing(string rawJsonValue, bool expectParsed)
    {
        var importer = CreateImporterReturningJson(FixtureWithCreatedAt(rawJsonValue));

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(79, result.Entries.Count);
        if (expectParsed)
        {
            Assert.NotNull(result.Metadata!.CreatedUtc);
        }
        else
        {
            Assert.Null(result.Metadata!.CreatedUtc);
        }
    }

    [Fact]
    public async Task ImportWithMetadataAsync_CreatedAtMissing_ParsesToNull()
    {
        var importer = CreateImporterReturningJson(FixtureWithoutCreatedAt());

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(79, result.Entries.Count);
        Assert.Null(result.Metadata!.CreatedUtc);
    }

    [Theory]
    [InlineData("\"2026-02-07T15:08:08.436920Z\"", true)]
    [InlineData("\"not-a-date\"", false)]
    [InlineData("123", false)]
    [InlineData("{}", false)]
    [InlineData("null", false)]
    public async Task ImportWithMetadataAsync_UpdatedAtVariants_ParsesToNullableTimestampWithoutThrowing(string rawJsonValue, bool expectParsed)
    {
        var importer = CreateImporterReturningJson(FixtureWithUpdatedAt(rawJsonValue));

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(79, result.Entries.Count);
        if (expectParsed)
        {
            Assert.NotNull(result.Metadata!.UpdatedUtc);
        }
        else
        {
            Assert.Null(result.Metadata!.UpdatedUtc);
        }
    }

    [Fact]
    public async Task ImportWithMetadataAsync_UpdatedAtMissing_ParsesToNull()
    {
        var importer = CreateImporterReturningJson(FixtureWithoutUpdatedAt());

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Equal(79, result.Entries.Count);
        Assert.Null(result.Metadata!.UpdatedUtc);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_BackgroundFixture_CapturesTimestampWhenBracketIsNull()
    {
        var importer = CreateImporterReturningFixture("archidekt-background-companion.json");

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.NotNull(result.Metadata);
        Assert.Null(result.Metadata!.EdhBracket);
        Assert.NotEqual(default, result.Metadata.CapturedUtc);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_BackgroundFixture_RecordsExactlyOneHttpRequest()
    {
        var (importer, handler) = CreateImporterAndHandlerReturningFixture("archidekt-background-companion.json");

        await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("3.5")]
    [InlineData("\"abc\"")]
    [InlineData("{}")]
    [InlineData("1e999")]
    public async Task ImportAsync_MalformedEdhBracket_EntriesUnaffected(string rawJsonValue)
    {
        var importer = CreateImporterReturningJson(FixtureWithEdhBracket(rawJsonValue));

        var entries = await importer.ImportAsync("https://archidekt.com/decks/3674983");

        Assert.Equal(79, entries.Count);
        Assert.Equal(2, entries.Count(entry => entry.Board == "commander"));
        Assert.DoesNotContain(entries, entry => string.Equals(entry.Category, "Companion", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ImportWithMetadataAsync_UnrecognizablePayload_RecordsNoCapture()
    {
        var importer = CreateImporterReturningJson("{}");

        var result = await importer.ImportWithMetadataAsync("https://archidekt.com/decks/3674983");

        Assert.Null(result.Metadata);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_SendsHonestUserAgentWithoutReferer()
    {
        var handler = new QueuedResponseHandler([(HttpStatusCode.OK, null, ReadFixture("archidekt-background-companion.json"))]);

        await CreateImporter(handler).ImportWithMetadataAsync("3674983");

        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(ArchidektUserAgent.Value, Assert.Single(handler.UserAgents));
        Assert.False(Assert.Single(handler.HasReferers));
        Assert.DoesNotContain("Mozilla", handler.UserAgents[0]);
        Assert.DoesNotContain("Chrome", handler.UserAgents[0]);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_ThreeConsecutive429s_ThrowsArchidektRateLimitedException()
    {
        var handler = new QueuedResponseHandler([(HttpStatusCode.TooManyRequests, null, string.Empty), (HttpStatusCode.TooManyRequests, null, string.Empty), (HttpStatusCode.TooManyRequests, null, string.Empty)]);

        var exception = await Assert.ThrowsAsync<ArchidektRateLimitedException>(() => CreateImporter(handler).ImportWithMetadataAsync("3674983"));

        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], _clock.Waits);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_ServerErrorThenOk_RetriesThroughTheGate()
    {
        var handler = new QueuedResponseHandler([(HttpStatusCode.ServiceUnavailable, null, string.Empty), (HttpStatusCode.OK, null, ReadFixture("archidekt-background-companion.json"))]);

        await CreateImporter(handler).ImportWithMetadataAsync("3674983");

        Assert.Equal(2, handler.RequestCount);
        Assert.Equal([TimeSpan.FromSeconds(3)], _clock.Waits);
        Assert.Equal(0, ArchidektThrottle.ConsecutiveRateLimitedResponses);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_PersistentServerError_ThrowsTransientFailureAfterThreeAttempts()
    {
        var handler = new QueuedResponseHandler([(HttpStatusCode.ServiceUnavailable, null, string.Empty), (HttpStatusCode.ServiceUnavailable, null, string.Empty), (HttpStatusCode.ServiceUnavailable, null, string.Empty)]);

        var exception = await Assert.ThrowsAsync<ArchidektTransientFailureException>(() => CreateImporter(handler).ImportWithMetadataAsync("3674983"));

        Assert.Contains("503", exception.Message);
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], _clock.Waits);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_StatusZero_ThrowsTransientFailure()
    {
        var handler = new QueuedResponseHandler([((HttpStatusCode)0, null, string.Empty)]);

        var exception = await Assert.ThrowsAsync<ArchidektTransientFailureException>(() => CreateImporter(handler).ImportWithMetadataAsync("3674983"));

        Assert.Contains("0", exception.Message);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_404DeckNotFound_ThrowsDeckNotFound()
    {
        var exception = await Assert.ThrowsAsync<ArchidektDeckNotFoundException>(() => CreateImporter(new QueuedResponseHandler([(HttpStatusCode.NotFound, null, "{\"error\":\"Deck not found.\"}")])).ImportWithMetadataAsync("3674983"));

        Assert.Equal("3674983", exception.DeckId);
        Assert.Equal("Archidekt API deck 3674983 returned 404 Not Found: {\"error\":\"Deck not found.\"}", exception.Message);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_404LowercaseBody_ThrowsDeckNotFound()
    {
        await Assert.ThrowsAsync<ArchidektDeckNotFoundException>(() => CreateImporter(new QueuedResponseHandler([(HttpStatusCode.NotFound, null, "deck NOT FOUND")])).ImportWithMetadataAsync("3674983"));
    }

    [Fact]
    public async Task ImportWithMetadataAsync_404OtherBody_ThrowsPlainInvalidOperation()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateImporter(new QueuedResponseHandler([(HttpStatusCode.NotFound, null, "missing")])).ImportWithMetadataAsync("3674983"));

        Assert.Equal(typeof(InvalidOperationException), exception.GetType());
    }

    [Fact]
    public async Task ImportWithMetadataAsync_403_ThrowsPlainInvalidOperation()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateImporter(new QueuedResponseHandler([(HttpStatusCode.Forbidden, null, string.Empty)])).ImportWithMetadataAsync("3674983"));

        Assert.Equal(typeof(InvalidOperationException), exception.GetType());
    }

    [Fact]
    public void DeckImporter_DefaultClient_HasNoClientLevelUserAgent()
    {
        var importer = new ArchidektApiDeckImporter();
        var restClient = (RestClient?)typeof(ArchidektApiDeckImporter)
            .GetField("_restClient", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.GetValue(importer);

        Assert.NotNull(restClient);
        Assert.Null(restClient!.Options.UserAgent);
    }

    [Fact]
    public async Task ImportWithMetadataAsync_AfterARecentPageCall_WaitsTheSharedInterval()
    {
        var recentHandler = new QueuedResponseHandler([(HttpStatusCode.OK, null, "{\"results\":[]}")]);
        await new ArchidektRecentDecksImporter(CreateRestClient(recentHandler)).ImportRecentDeckIdsPageAsync(1);
        var deckHandler = new QueuedResponseHandler([(HttpStatusCode.OK, null, ReadFixture("archidekt-background-companion.json"))]);

        await CreateImporter(deckHandler).ImportWithMetadataAsync("3674983");

        Assert.Equal([TimeSpan.FromSeconds(3)], _clock.Waits);
    }

    private static ArchidektApiDeckImporter CreateImporter(QueuedResponseHandler handler)
        => new(CreateRestClient(handler));

    private static RestClient CreateRestClient(HttpMessageHandler handler)
        => new(new RestClientOptions
        {
            BaseUrl = new Uri("https://archidekt.com"),
            ConfigureMessageHandler = _ => handler,
            UserAgent = null,
        });

    private static (ArchidektApiDeckImporter Importer, FixtureMessageHandler Handler) CreateImporterAndHandlerReturningJson(string json)
    {
        var handler = new FixtureMessageHandler(json);
        var restClient = new RestClient(new RestClientOptions
        {
            BaseUrl = new Uri("https://archidekt.com"),
            ConfigureMessageHandler = _ => handler
        });

        return (new ArchidektApiDeckImporter(restClient), handler);
    }

    private static (ArchidektApiDeckImporter Importer, FixtureMessageHandler Handler) CreateImporterAndHandlerReturningFixture(string fileName)
        => CreateImporterAndHandlerReturningJson(ReadFixture(fileName));

    private static ArchidektApiDeckImporter CreateImporterReturningJson(string json)
        => CreateImporterAndHandlerReturningJson(json).Importer;

    private static ArchidektApiDeckImporter CreateImporterReturningFixture(string fileName)
        => CreateImporterAndHandlerReturningFixture(fileName).Importer;

    private static string FixtureWithEdhBracket(string rawJsonValue)
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"edhBracket\":null", $"\"edhBracket\":{rawJsonValue}", StringComparison.Ordinal);

    private static string FixtureWithoutEdhBracket()
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"edhBracket\":null,", string.Empty, StringComparison.Ordinal);

    private static string FixtureWithDeckFormat(string rawJsonValue)
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"deckFormat\":3", $"\"deckFormat\":{rawJsonValue}", StringComparison.Ordinal);

    private static string FixtureWithoutDeckFormat()
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"deckFormat\":3,", string.Empty, StringComparison.Ordinal);

    private static string FixtureWithTheorycrafted(string rawJsonValue)
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"theorycrafted\":false", $"\"theorycrafted\":{rawJsonValue}", StringComparison.Ordinal);

    private static string FixtureWithoutTheorycrafted()
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"theorycrafted\":false,", string.Empty, StringComparison.Ordinal);

    private static string FixtureWithCreatedAt(string rawJsonValue)
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"createdAt\":\"2022-12-13T12:45:24.123628Z\"", $"\"createdAt\":{rawJsonValue}", StringComparison.Ordinal);

    private static string FixtureWithoutCreatedAt()
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"createdAt\":\"2022-12-13T12:45:24.123628Z\",", string.Empty, StringComparison.Ordinal);

    private static string FixtureWithUpdatedAt(string rawJsonValue)
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"updatedAt\":\"2026-02-07T15:08:08.436920Z\"", $"\"updatedAt\":{rawJsonValue}", StringComparison.Ordinal);

    private static string FixtureWithoutUpdatedAt()
        => ReadFixture("archidekt-background-companion.json")
            .Replace("\"updatedAt\":\"2026-02-07T15:08:08.436920Z\",", string.Empty, StringComparison.Ordinal);

    private static string ReadFixture(string fileName)
        => File.ReadAllText(Path.Combine(RepositoryRoot(), "DeckFlow.Hosting.Tests", "Fixtures", fileName));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Unable to locate repository root.");
    }

    private sealed class RecordingClock
    {
        private readonly object _sync = new();

        public DateTimeOffset Now { get; private set; } = new(2026, 10, 5, 12, 0, 0, TimeSpan.Zero);

        public List<TimeSpan> Waits { get; } = [];

        public DateTimeOffset UtcNow()
        {
            lock (_sync)
            {
                return Now;
            }
        }

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                Waits.Add(delay);
                Now += delay;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class QueuedResponseHandler(IEnumerable<(HttpStatusCode Status, string? RetryAfter, string Body)> responses) : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string? RetryAfter, string Body)> _responses = new(responses);

        public int RequestCount { get; private set; }

        public List<string> UserAgents { get; } = [];

        public List<bool> HasReferers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_responses.Count == 0)
            {
                throw new InvalidOperationException("unexpected extra Archidekt request");
            }

            RequestCount++;
            request.Headers.NonValidated.TryGetValues("User-Agent", out var userAgents);
            UserAgents.Add(string.Join("|", userAgents));
            HasReferers.Add(request.Headers.Referrer is not null);
            var response = _responses.Dequeue();
            var message = new HttpResponseMessage(response.Status)
            {
                Content = new StringContent(response.Body)
            };
            if (response.RetryAfter is not null)
            {
                message.Headers.TryAddWithoutValidation("Retry-After", response.RetryAfter);
            }

            return Task.FromResult(message);
        }
    }

    private sealed class FixtureMessageHandler(string content) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content)
            });
        }
    }
}
