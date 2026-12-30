using System.Text.Json;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.Goldfish;
using Xunit;
using Fixture = DeckFlow.Core.Tests.AgentTools.GoldfishToolTests.Fixture;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class SwapTestToolTests
{
    [Theory]
    [InlineData("--swap \"A > B\"", null, "[[\"A > B\"]]")]
    [InlineData("--swap \"A > B; C > D\"", null, "[[\"A > B\",\"C > D\"]]")]
    [InlineData("", """{"swaps":["C > D"]}""", "[[\"C > D\"]]")]
    [InlineData("--swap \"A > B\" --swap \"E > F\"", """{"swaps":["C > D","G > H"]}""",
        "[[\"A > B\"],[\"E > F\"],[\"C > D\"],[\"G > H\"]]")]
    public async Task ParsesVariantsInInputOrder(string options, string? file, string expected)
    {
        var service = new RecordingSwapService();
        using var fixture = new Fixture { SwapService = service };
        string fileOption = file is null ? "" : await WriteSwapsFileAsync(fixture, file);
        await AssertInputErrorAsync(fixture, $"{options} {fileOption}", "Recorded swap request.");
        var request = Assert.Single(service.Requests);
        var expectedVariants = JsonSerializer.Deserialize<string[][]>(expected)!;
        Assert.Equal(expectedVariants.Length, request.Variants.Count);
        for (int i = 0; i < expectedVariants.Length; i++)
        {
            Assert.Equal(expectedVariants[i].Select(pair =>
            {
                var names = pair.Split(" > ");
                return (names[0], names[1]);
            }), request.Variants[i].Select(pair => (pair.Out, pair.In)));
        }
    }

    [Theory]
    [InlineData("", null, "1 to 40")]
    [InlineData("--swap \"A B\"", null, "' > '")]
    [InlineData("--swap \"A>B\"", null, "' > '")]
    [InlineData("--swap \"A > B > C\"", null, "exactly one")]
    [InlineData("--swap \"A >  ; C > D\"", null, "non-blank")]
    [InlineData("--swap \"A > B\" --bracket 2", null, "--bracket")]
    [InlineData("--swap \"A > B\"", """{"typo":[]}""", "typo")]
    [InlineData("--swap \"A > B\"", """{"tutors":[]}""", "tutors")]
    [InlineData("--swap \"A > B\"", """{"interaction":{"A":{"typo":[]}}}""", "typo")]
    [InlineData("--swap \"A > B\"", """{"interaction":{"A":{"jobs":["Draw"]}}}""", "Draw")]
    [InlineData("--swap \"A > B\"", """{"interaction":{"A":{"jobs":[2]}}}""", "2")]
    [InlineData("--swap \"A > B\"", """{"interaction":{"A":{"jobs":["2"]}}}""", "2")]
    [InlineData("--swap \"A > B\"", """{"interaction":{"A":{"hits":["Player"]}}}""", "Player")]
    [InlineData("--swap \"A > B\"", "{", "Cannot read swaps file")]
    public async Task InputErrorsPrecedePreparation(string options, string? file, string message)
    {
        var service = new RecordingSwapService();
        using var fixture = new Fixture { SwapService = service };
        string fileOption = file is null ? "" : await WriteSwapsFileAsync(fixture, file);
        await AssertInputErrorAsync(fixture, $"{options} {fileOption}", message);
        Assert.Empty(service.Requests);
        Assert.Empty(fixture.LoadedSources);
    }

    [Fact]
    public void Review09TrustReportsOnlyNewSkippedCombosWithTheirVariant()
    {
        var commander = new GoldfishCard { Name = "Commander" };
        var deck = new GoldfishDeck([commander],
            Enumerable.Repeat(new GoldfishCard { Name = "Island" }, 60).ToArray(), []);
        var shared = new GoldfishSkippedCombo(["Existing Piece"], "Existing reason.");
        var added = new GoldfishSkippedCombo(["New Piece", "Partner"], "New payoff reason.");
        var current = new PreparedVariant("Current", [], [], deck, [shared]);
        var changed = current with
        {
            Id = "Variant with new combo",
            SkippedCombos = [shared, added]
        };
        var unchanged = current with { Id = "Variant with shared combo" };
        var interaction = new InteractionSummary([], Enum.GetValues<InteractionJob>().ToDictionary(job => job, _ => 0),
            new Dictionary<InteractionTarget, int>(), 0, 0, new Dictionary<string, int>(), []);
        PreparedVariant[] variants = [changed, unchanged];
        var report = new SwapTestReport(8, null, interaction, variants.Select(variant => new SwapTestVariantReport(
            variant.Id, variant.Swaps, new(SwapVerdict.NotConfirmed, [], [], []), new(0, 0), null, interaction)).ToArray());
        var data = new SwapTestData(new(current, variants, []), report, 3, 1);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(data,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var trust = json.RootElement.GetProperty("trustCheck");
        Assert.Single(trust.GetProperty("skippedCombos").EnumerateArray());
        var entry = Assert.Single(trust.GetProperty("addedSkippedCombos").EnumerateArray()).GetRawText();
        Assert.Contains(changed.Id, entry);
        Assert.Contains("New Piece", entry);
        Assert.Contains("Partner", entry);
        Assert.Contains(added.Reason, entry);
        Assert.DoesNotContain("Existing Piece", entry);

        string packet = SwapTestText.Format(data);
        Assert.DoesNotContain(unchanged.Id, entry);
        string trustText = packet[packet.IndexOf("Trust check", StringComparison.Ordinal)..];
        Assert.Contains(changed.Id, trustText);
        Assert.Contains("New Piece + Partner", trustText);
        Assert.Contains(added.Reason, trustText);
        Assert.DoesNotContain(unchanged.Id, trustText);
        var currentOnly = new SwapTestData(new(current, [], []), new(8, null, interaction, []), 3, 1);
        Assert.DoesNotContain(added.Reason, SwapTestText.Format(currentOnly));
    }

    [Fact]
    public async Task RejectsFortyOneVariantsBeforePreparation()
    {
        var service = new RecordingSwapService();
        using var fixture = new Fixture { SwapService = service };
        await AssertInputErrorAsync(fixture, string.Join(" ", Enumerable.Repeat("--swap \"A > B\"", 41)), "1 to 40");
        Assert.Empty(service.Requests);
    }

    [Fact]
    public async Task MissingFileNamesPathBeforePreparation()
    {
        var service = new RecordingSwapService();
        using var fixture = new Fixture { SwapService = service };
        string path = Path.Combine(fixture.DataDirectory, "missing.json");
        await AssertInputErrorAsync(fixture, $"--swap \"A > B\" --swaps-file \"{path}\"", "missing.json");
        Assert.Empty(service.Requests);
    }

    [Fact]
    public async Task SelfSwapReportsNoRealDifferenceAndZeros()
    {
        using var fixture = new Fixture();
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Island > Island\""));
        using var result = fixture.ReadResult();
        var variant = FirstVariant(Data(result));
        Assert.Equal("NoRealDifference", variant.GetProperty("verdict").GetString());
        var measurement = variant.GetProperty("measurement");
        Assert.Equal(0d, measurement.GetProperty("differencePercentagePoints").GetDouble());
        Assert.Equal(0d, measurement.GetProperty("marginPercentagePoints").GetDouble());
        var paired = measurement.GetProperty("pairedHeadline");
        Assert.Equal(0d, paired.GetProperty("lowerPercentagePoints").GetDouble());
        Assert.Equal(0d, paired.GetProperty("upperPercentagePoints").GetDouble());
        Assert.Equal(0, paired.GetProperty("beforeOnly").GetInt32());
        Assert.Equal(0, paired.GetProperty("afterOnly").GetInt32());
        Assert.Equal(0, paired.GetProperty("accessedEither").GetInt32());
        int games = paired.GetProperty("games").GetInt32();
        Assert.True(games > 0);
        Assert.Equal(games, paired.GetProperty("bothWin").GetInt32() + paired.GetProperty("neitherWin").GetInt32());
        Assert.Equal(games, measurement.GetProperty("pairedNormalPace").GetProperty("games").GetInt32());
        Assert.Equal(JsonValueKind.Null, Data(result).GetProperty("opponentDelay").ValueKind);
        var normalPace = Assert.Single(measurement.GetProperty("opponentWinRateDifferences").EnumerateArray());
        Assert.Equal(0, normalPace.GetProperty("opponentDelay").GetInt32());
        var packet = result.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains($"Solo wins by turn {Data(result).GetProperty("headlineTurn").GetInt32()}:", packet);
        Assert.Contains("95% paired interval 0 to 0 points", packet);
        Assert.Contains("Opponent win rate at normal pace", packet);
        Assert.Contains("No tested opponent delay reached a 10% baseline win rate during screening.", packet);
        Assert.DoesNotContain("changed by", packet);
        Assert.DoesNotContain("Fits your plan:", packet);
        Assert.Equal(0, variant.GetProperty("fitsYourPlan").GetArrayLength());
        Assert.Contains(fixture.SpellbookEntries, entry => entry.Name == "Island");
        Assert.Equal(measurement.GetProperty("currentWinPercent").GetDouble(), measurement.GetProperty("variantWinPercent").GetDouble());
    }

    [Fact]
    public async Task DistinctSwapReportsChangedCardExposureOnlyForSoloConfirmation()
    {
        using var fixture = new Fixture
        {
            Payoff = new ScryfallCard("Fast Finisher", "{0}", "Creature — Fish", "Haste", "20", "20", [], [], null, null, null),
            ReplacementCard = new ScryfallCard("Replacement", "{0}", "Artifact", null, null, null, [], [], null, null, null),
        };
        int exitCode = await InvokeAsync(fixture, "--swap \"Fast Finisher > Replacement\"");
        using var result = fixture.ReadResult();
        Assert.True(exitCode == 0, result.RootElement.GetRawText());
        var measurement = FirstVariant(Data(result)).GetProperty("measurement");
        var paired = measurement.GetProperty("pairedHeadline");

        int accessed = paired.GetProperty("accessedEither").GetInt32();
        Assert.InRange(accessed, 1, paired.GetProperty("games").GetInt32());
        var outcomes = paired.GetProperty("accessedOutcomes");
        Assert.Equal(accessed, outcomes.EnumerateObject().Sum(property => property.Value.GetInt32()));
        Assert.False(measurement.GetProperty("pairedNormalPace").TryGetProperty("accessedEither", out _));
        Assert.Contains("A swapped card was accessed by turn", result.RootElement.GetProperty("packet").GetString());
    }

    [Fact]
    public async Task ConfirmedSwapReportsPlanFitInTextAndJson()
    {
        const string fit = "City of Death: historic.";
        using var fixture = new Fixture { SwapRunner = new ScreenOnlyRunner { PlanFit = [fit] } };
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Island > Island\""));
        using var result = fixture.ReadResult();
        var variant = FirstVariant(Data(result));
        Assert.Equal(fit, Assert.Single(variant.GetProperty("fitsYourPlan").EnumerateArray()).GetString());
        Assert.Contains($"Fits your plan: {fit}", result.RootElement.GetProperty("packet").GetString());
    }

    [Fact]
    public async Task CurrentListMatchesGoldfishTool()
    {
        using var fixture = new Fixture
        {
            Payoff = new ScryfallCard("Fast Finisher", "{0}", "Creature — Fish", "Haste", "20", "20", [], [], null, null, null),
        };
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Island > Island\" --bracket 4 --seed 1"));
        using var swapResult = fixture.ReadResult();
        var swapData = Data(swapResult);
        int turn = swapData.GetProperty("headlineTurn").GetInt32();
        double current = FirstVariant(swapData).GetProperty("measurement").GetProperty("currentWinPercent").GetDouble();
        Assert.True(current > 0);
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 4 --seed 1", games: 10_000));
        using var goldfish = fixture.ReadResult();
        double solo = Data(goldfish).GetProperty("solo").GetProperty("cumulativeWins")[turn - 1].GetDouble();
        Assert.Equal(100 * solo, current, precision: 9);
    }

    [Fact]
    public async Task TrustCheckListsUnreadLinesOfApproximateCards()
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = "Mark the first signal.\nMark the second signal.",
            SwapRunner = new ScreenOnlyRunner()
        };
        await SaveApproximateReadingAsync(fixture);
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Combo Piece > Combo Piece\""));
        using var result = fixture.ReadResult();
        var trust = Data(result).GetProperty("trustCheck");
        var card = Assert.Single(trust.GetProperty("coverage").GetProperty("approximateUnreadLines").EnumerateArray());
        Assert.Equal("Combo Piece", card.GetProperty("name").GetString());
        Assert.Equal("Mark the second signal.", card.GetProperty("lines")[0].GetProperty("text").GetString());
        var swapped = Assert.Single(trust.GetProperty("swappedCards").EnumerateArray());
        Assert.Equal("Mark the second signal.", swapped.GetProperty("unreadLines")[0].GetProperty("text").GetString());
        var packet = result.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Cards with approximate readings (1):", packet);
        Assert.Contains("  Combo Piece. Still unread: Mark the second signal.", packet);
    }

    [Fact]
    public async Task ReadingsFileIsUnchanged()
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = "Mark the first signal.",
            SwapRunner = new ScreenOnlyRunner()
        };
        await SaveApproximateReadingAsync(fixture);
        byte[] before = await File.ReadAllBytesAsync(fixture.SavedPath);
        File.SetLastWriteTimeUtc(fixture.SavedPath, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var timestamp = File.GetLastWriteTimeUtc(fixture.SavedPath);
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Combo Piece > Combo Piece\""));
        using var result = fixture.ReadResult();
        Assert.Equal(1, Data(result).GetProperty("trustCheck").GetProperty("coverage").GetProperty("approximateCopies").GetInt32());
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.SavedPath));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(fixture.SavedPath));
    }

    [Fact]
    public async Task NoAiCardsIgnoresSavedReadings()
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = "Mark the first signal.",
            SwapRunner = new ScreenOnlyRunner()
        };
        await SaveApproximateReadingAsync(fixture);
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Combo Piece > Combo Piece\" --no-ai-cards"));
        using var result = fixture.ReadResult();
        var card = Assert.Single(Data(result).GetProperty("trustCheck").GetProperty("swappedCards").EnumerateArray());
        Assert.Equal("None", card.GetProperty("readingStatus").GetString());
        Assert.False(card.GetProperty("approximate").GetBoolean());
    }

    [Fact]
    public async Task TextStartsWithTheVerdictAndOmitsUnconfirmedPercentages()
    {
        using var fixture = new Fixture { SwapRunner = new ScreenOnlyRunner() };
        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Island > Island\""));
        using var result = fixture.ReadResult();
        string packet = result.RootElement.GetProperty("packet").GetString()!;
        Assert.StartsWith("Not confirmed: Island > Island", packet);
        Assert.Contains("Only screened", packet);
        Assert.DoesNotContain("%", packet);
        Assert.DoesNotContain("Fits your plan:", packet);
        Assert.Equal(0, FirstVariant(Data(result)).GetProperty("fitsYourPlan").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, FirstVariant(Data(result)).GetProperty("measurement").ValueKind);
    }

    [Fact]
    public void TrustCheckGroupsApproximateCardsAndPunctuatesSkippedCombos()
    {
        var first = new GoldfishCard
        {
            Name = "First, the Reader",
            Lines = [new("An approximate line.", GoldfishLineStatus.Approximate)],
        };
        var second = first with { Name = "Second Reader" };
        var unread = new GoldfishCard
        {
            Name = "Unread Card",
            Lines = [new("An unread line.", GoldfishLineStatus.Unread)],
        };
        var deck = new GoldfishDeck([first], [second, unread, .. Enumerable.Repeat(new GoldfishCard { Name = "Island" }, 58)], []);
        var current = new PreparedVariant("Current", [], [], deck,
            [new([first.Name, second.Name], "No supported payoff.")]);
        var interaction = new InteractionSummary([], new Dictionary<InteractionJob, int>(),
            new Dictionary<InteractionTarget, int>(), 0, 0, new Dictionary<string, int>(), [first.Name, second.Name]);
        var packet = SwapTestText.Format(new SwapTestData(new(current, [], []), new(8, null, interaction, []), 3, 1));

        Assert.Contains("Cards with unread text (1): Unread Card", packet);
        Assert.Contains($"Cards with approximate readings (2):{Environment.NewLine}  First, the Reader; Second Reader", packet);
        Assert.Contains("Combos the simulator can't win with (1):", packet);
        Assert.Contains("First, the Reader + Second Reader: No supported payoff.", packet);
        Assert.Contains("Unclear cards: First, the Reader; Second Reader", packet);
    }

    [Fact]
    public async Task OwnerCorrectionChangesCountsAndIsMarked()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        string file = await WriteSwapsFileAsync(fixture,
            """{"swaps":["Combo Piece > Combo Piece"],"interaction":{"Cómbó Piece":{"jobs":["removeone"],"hits":["creature"]}}}""");
        Assert.Equal(0, await InvokeAsync(fixture, file));
        using var result = fixture.ReadResult();
        var interaction = Data(result).GetProperty("interaction");
        Assert.Equal(1, interaction.GetProperty("counts").GetProperty("RemoveOne").GetInt32());
        var card = Assert.Single(interaction.GetProperty("cards").EnumerateArray());
        Assert.Equal("Combo Piece", card.GetProperty("name").GetString());
        Assert.True(card.GetProperty("fromOwner").GetBoolean());
        Assert.Equal("Creature", card.GetProperty("hits")[0].GetString());
    }

    [Fact]
    public async Task CorrectionForAbsentCardIsAnInputError()
    {
        using var fixture = new Fixture();
        string file = await WriteSwapsFileAsync(fixture,
            """{"swaps":["Island > Island"],"interaction":{"Plains":{"jobs":[]}}}""");
        await AssertInputErrorAsync(fixture, file, "Interaction card 'Plains'");
    }

    [Theory]
    [InlineData("--swap \"Islond > Island\"", "Did you mean 'Island'?")]
    [InlineData("--swap \"Island > Island\" --swap \"Island > Island\"", "The swap 'Island > Island' is listed twice.")]
    public async Task NameAndDuplicateErrorsReachTheUser(string options, string message)
    {
        using var fixture = new Fixture();
        await AssertInputErrorAsync(fixture, options, message);
    }

    [Fact]
    public async Task TutorFromSwapsFileCounts()
    {
        var runner = new ScreenOnlyRunner();
        using var fixture = new Fixture { IncludeComboPiece = true, SwapRunner = runner };
        string file = await WriteSwapsFileAsync(fixture,
            """{"swaps":["Island > Island"],"tutors":{"Cómbo Piece":["island"],"Island":[]}}""");

        Assert.Equal(0, await InvokeAsync(fixture, file));
        Assert.NotNull(runner.TutorTargets);
        Assert.Equal("Island", Assert.Single(runner.TutorTargets["Combo Piece"]));
        Assert.Empty(runner.TutorTargets["Island"]);
    }

    [Theory]
    [InlineData("""{"Plains":["Island"]}""", "Tutor card 'Plains'")]
    [InlineData("""{"Island":["Plains"]}""", "Tutor target 'Plains'")]
    [InlineData("""{"Island":[],"Ísland":[]}""", "More than one tutor resolves to 'Island'")]
    public async Task TutorNameErrorsReachTheUser(string tutors, string message)
    {
        using var fixture = new Fixture();
        string file = await WriteSwapsFileAsync(fixture, "{\"swaps\":[\"Island > Island\"],\"tutors\":" + tutors + "}");
        await AssertInputErrorAsync(fixture, file, message);
    }

    [Theory]
    [InlineData("[]", "Expected an object for tutors")]
    [InlineData("""{"Island":"Island"}""", "Expected an array of names")]
    [InlineData("""{" ":[]}""", "non-blank tutor name")]
    public async Task MalformedTutorsFailBeforePreparation(string tutors, string message)
    {
        var recorder = new RecordingSwapService();
        using var fixture = new Fixture { SwapService = recorder };
        string file = await WriteSwapsFileAsync(fixture, "{\"swaps\":[\"Island > Island\"],\"tutors\":" + tutors + "}");

        await AssertInputErrorAsync(fixture, file, message);
        Assert.Empty(recorder.Requests);
    }

    [Fact]
    public async Task ComboOddsAppearInTextAndJson()
    {
        var before = new ComboOddsResult([(7, 0.009, 0.031)], ["Tutor"], ["Unread"]);
        var after = new ComboOddsResult([(7, 0.012, 0.04)], ["tutor", "New Tutor"], []);
        var runner = new ScreenOnlyRunner { Odds = new(before, after, [["A", "B"]], [["C", "D"]]) };
        using var fixture = new Fixture { SwapRunner = runner };

        Assert.Equal(0, await InvokeAsync(fixture, "--swap \"Island > Island\""));
        using var result = fixture.ReadResult();
        var odds = FirstVariant(Data(result)).GetProperty("comboOdds");
        const string meaning = "Chance of having seen every piece of a listed combo. This is not a chance of winning. Mana is ignored.";
        Assert.Equal(meaning, odds.GetProperty("meaning").GetString());
        var row = Assert.Single(odds.GetProperty("rows").EnumerateArray());
        Assert.Equal(7, row.GetProperty("cardsSeen").GetInt32());
        Assert.Equal(0.9, row.GetProperty("currentPercent").GetDouble(), 8);
        Assert.Equal(1.2, row.GetProperty("variantPercent").GetDouble(), 8);
        Assert.Equal(3.1, row.GetProperty("currentPercentWithTutors").GetDouble(), 8);
        Assert.Equal(4.0, row.GetProperty("variantPercentWithTutors").GetDouble(), 8);
        string packet = result.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Combo odds", packet);
        Assert.Contains("By 7 cards seen: 0.9% -> 1.2%, counting tutors 3.1% -> 4.0%", packet);
        Assert.Contains("Combos gained: A + B", packet);
        Assert.Contains("Combos lost: C + D", packet);
        Assert.Contains("Tutors counted: Tutor; New Tutor", packet);
        Assert.Contains("Tutors not counted: Unread.", packet);
        Assert.Contains(meaning, packet);
    }

    private static Task<int> InvokeAsync(Fixture fixture, string options) =>
        fixture.InvokeToolAsync($"swap-test --knowledge-source local --deck - {options}");

    private static async Task AssertInputErrorAsync(Fixture fixture, string options, string message)
    {
        Assert.Equal(4, await InvokeAsync(fixture, options));
        using var result = fixture.ReadResult();
        var error = result.RootElement.GetProperty("error");
        Assert.Equal("input", error.GetProperty("code").GetString());
        Assert.Contains(message, error.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> WriteSwapsFileAsync(Fixture fixture, string json)
    {
        string path = Path.Combine(fixture.DataDirectory, "swaps.json");
        await File.WriteAllTextAsync(path, json);
        return $"--swaps-file \"{path}\"";
    }

    [Fact]
    public async Task CommandLineOutput_UnchangedAfterExtraction()
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            Candidate = new(
                "Candidate Rock", "{1}", "Artifact", "{T}: Add {C}.", null, null, [], [], null, null, null,
                ProducedMana: ["C"], Legalities: new Dictionary<string, string> { ["commander"] = "legal" }),
            ComboOracleText = "Mark the first signal.\nMark the second signal.",
        };
        await SaveApproximateReadingAsync(fixture);
        string file = await WriteSwapsFileAsync(fixture, """
            {
              "swaps": ["Combo Piece > Candidate Rock", "Island > Island"],
              "interaction": {"Cómbó Piece": {"jobs": ["removeone"], "hits": ["creature"]}},
              "tutors": {"Combo Piece": ["Island"]}
            }
            """);
        Assert.Equal(0, await InvokeAsync(fixture, file));
        using var result = fixture.ReadResult();

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            WriteNormalized(writer, result.RootElement);
        }

        string actual = System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan).ReplaceLineEndings("\n") + "\n";
        string expectedPath = Path.Combine(AppContext.BaseDirectory, "AgentTools", "Fixtures", "swap-test-baseline.json");
        if (File.Exists(expectedPath)
            && string.Equals((await File.ReadAllTextAsync(expectedPath)).ReplaceLineEndings("\n"), actual, StringComparison.Ordinal))
        {
            return;
        }

        string actualPath = Path.Combine(AppContext.BaseDirectory, "swap-test-baseline.actual.json");
        await File.WriteAllTextAsync(actualPath, actual);
        Assert.Fail($"Swap-test baseline is missing or different. Normalized actual output: {actualPath}");

        void WriteNormalized(Utf8JsonWriter writer, JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (var property in element.EnumerateObject())
                    {
                        writer.WritePropertyName(property.Name);
                        WriteNormalized(writer, property.Value);
                    }

                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in element.EnumerateArray())
                    {
                        WriteNormalized(writer, item);
                    }

                    writer.WriteEndArray();
                    break;
                case JsonValueKind.String:
                    writer.WriteStringValue(element.GetString()!
                        .Replace("\r\n", "\n", StringComparison.Ordinal)
                        .Replace(fixture.DataDirectory, "<data-directory>", StringComparison.Ordinal));
                    break;
                default:
                    element.WriteTo(writer);
                    break;
            }
        }
    }

    private static async Task SaveApproximateReadingAsync(Fixture fixture)
    {
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, $"[{GoldfishToolTests.ApproximateReading("Mark the first signal.")}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        Assert.True(File.Exists(fixture.SavedPath));
    }

    private static JsonElement Data(JsonDocument result) => result.RootElement.GetProperty("data");

    private static JsonElement FirstVariant(JsonElement data) => data.GetProperty("variants")[0];

    private sealed class RecordingSwapService : IGoldfishSwapService
    {
        public List<SwapRequest> Requests { get; } = [];

        public Task<PreparedSwapTest> PrepareAsync(SwapRequest request, CancellationToken cancellationToken = default,
            GoldfishCardRules? cardRules = null)
        {
            Requests.Add(request);
            throw new InvalidOperationException("Recorded swap request.");
        }
    }

    private sealed class ScreenOnlyRunner : ISwapTestRunner
    {
        public SwapComboOdds? Odds { get; init; }
        public IReadOnlyList<string> PlanFit { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<string>>? TutorTargets { get; private set; }

        public SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
            IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
            CancellationToken cancellationToken = default)
        {
            TutorTargets = tutorTargets;
            var interaction = new InteractionSummary([], Enum.GetValues<InteractionJob>().ToDictionary(job => job, _ => 0),
                new Dictionary<InteractionTarget, int>(), 0, 0, new Dictionary<string, int>(), []);
            var verdict = Odds is null && PlanFit.Count == 0 ? SwapVerdict.NotConfirmed : SwapVerdict.CannotTell;
            return new(8, null, interaction, prepared.Variants.Select(variant => new SwapTestVariantReport(variant.Id,
                variant.Swaps, new(verdict, [], [], []) { FitsYourPlan = PlanFit }, new(0.025, 0.005), null, interaction)
            { ComboOdds = Odds }).ToArray());
        }
    }
}
