using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentSwapTestProjectionTests
{
    /// <summary>Compares populated swap-test data with the CLI JSON and checks its stored round trip.</summary>
    [Fact]
    public void ProjectSwapTest_PopulatedReport_MatchesCommandLineAndRoundTrips()
    {
        var store = new AgentRunStore(null, new DriveInfoAgentRunRootProbe(), TimeProvider.System);
        string directory = Path.GetTempPath();
        var session = new AgentObservationSession(store, Guid.NewGuid().ToString("D"), directory, directory,
            TimeProvider.System, _ => null);
        string[] warnings = ["First fixture warning.", "Second fixture warning.", "Third fixture warning."];
        var data = CreateData();
        var cli = JsonSerializer.SerializeToElement(data, AgentToolJson.Options(pretty: false));
        var projected = session.ProjectSwapTest(data, bracketDefaulted: true, "fixture simulator version", warnings);
        var observed = JsonSerializer.SerializeToElement(projected, AgentCommandJson.Output);

        var cliVariants = cli.GetProperty("variants");
        Assert.Equal(2, cliVariants.GetArrayLength());
        var variants = cliVariants.EnumerateArray().ToArray();
        var numbers = variants.Select((variant, index) => (Id: variant.GetProperty("id").GetString()!, Number: index + 1))
            .ToDictionary(variant => variant.Id, variant => variant.Number, StringComparer.Ordinal);
        var trust = cli.GetProperty("trustCheck");
        AssertNonEmptyArrays(trust, "supportedCombos", "skippedCombos", "addedSkippedCombos", "swappedCards");
        var addedSkipped = Assert.Single(trust.GetProperty("addedSkippedCombos").EnumerateArray());
        Assert.Equal(variants[1].GetProperty("id").GetString(), addedSkipped.GetProperty("variant").GetString());

        var coverage = trust.GetProperty("coverage");
        AssertNonEmptyArrays(coverage, "partialCards", "noneCards", "approximateUnreadLines", "incompleteCommanders");
        Assert.True(coverage.GetProperty("aiReadLineCopies").GetInt32() > 0);
        var readings = coverage.GetProperty("approximateUnreadLines").EnumerateArray()
            .SelectMany(card => card.GetProperty("lines").EnumerateArray());
        Assert.Contains(readings, line => line.TryGetProperty("approximationReason", out var reason)
            && reason.ValueKind == JsonValueKind.String);

        var swapped = trust.GetProperty("swappedCards");
        Assert.Contains(swapped.EnumerateArray(), card =>
            card.GetProperty("readingStatus").GetString() != nameof(GoldfishCardStatus.Full)
            && card.GetProperty("unreadLines").GetArrayLength() > 0);
        Assert.Contains(swapped.EnumerateArray(), card => card.GetProperty("approximate").GetBoolean());
        Assert.Collection(projected.TrustCheck.SkippedCombos,
            combo => Assert.False(combo.NoSupportedPayoff),
            combo => Assert.True(combo.NoSupportedPayoff));

        var before = cli.GetProperty("interaction");
        AssertNonEmptyArrays(before, "cards", "unclearCards");
        var measurementValues = new List<double>();
        foreach (var variant in variants)
        {
            AssertNonEmptyArrays(variant, "reasons", "givesUp", "notes", "fitsYourPlan", "countedCardsAdded",
                "countedCardsRemoved");
            var after = variant.GetProperty("interactionAfter");
            AssertNonEmptyArrays(after, "cards", "unclearCards");
            Assert.False(JsonElement.DeepEquals(before, after));
            Assert.False(JsonElement.DeepEquals(variant.GetProperty("countedCardsAdded"),
                variant.GetProperty("countedCardsRemoved")));

            var odds = variant.GetProperty("comboOdds");
            AssertNonEmptyArrays(odds, "rows", "tutorsCounted", "tutorsNotCounted", "combosAdded", "combosRemoved");
            Assert.False(JsonElement.DeepEquals(odds.GetProperty("combosAdded"), odds.GetProperty("combosRemoved")));
            foreach (var row in odds.GetProperty("rows").EnumerateArray())
                NonZeroNumbers(row, "cardsSeen", "currentPercent", "variantPercent", "currentPercentWithTutors", "variantPercentWithTutors");

            var measurement = variant.GetProperty("measurement");
            measurementValues.AddRange(NonZeroNumbers(measurement, "currentWinPercent", "variantWinPercent",
                "differencePercentagePoints", "marginPercentagePoints"));
            NonZeroNumbers(measurement.GetProperty("cappedAverageWinTurnDifference"), "differenceTurns", "marginTurns");
            NonZeroNumbers(variant.GetProperty("screenedDifference"), "differencePercentagePoints", "marginPercentagePoints");
            var opponents = measurement.GetProperty("opponentWinRateDifferences");
            Assert.Equal(2, opponents.GetArrayLength());
            var differences = opponents.EnumerateArray().Select(opponent => NonZeroNumbers(opponent.GetProperty("winRateDifference"),
                "differencePercentagePoints", "marginPercentagePoints")[0]).ToArray();
            Assert.NotEqual(differences[0], differences[1]);
        }

        var paired = Assert.IsType<ObservedSwapMeasurement>(projected.Variants[0].Measurement);
        Assert.Equal(new ObservedSwapPairedEvidence(100, 16, 5, 15, 64, 28,
            new(3, 4, 8, 13), -12.5, 25), paired.PairedHeadline);
        Assert.Equal(new ObservedSwapPairedEvidence(100, 7, 8, 10, 75, null, null, -25, 12.5),
            paired.PairedNormalPace);

        Assert.All(measurementValues.GroupBy(value => value), group => Assert.Single(group));
        AgentCommandTests.AssertSwapProjection(cli, observed, numbers);
        Assert.True(observed.GetProperty("bracketDefaulted").GetBoolean());
        Assert.Equal("fixture simulator version", observed.GetProperty("simulatorVersion").GetString());
        AgentCommandTests.AssertSwapProjection(JsonSerializer.SerializeToElement(warnings),
            observed.GetProperty("warnings"), numbers);

        string stored = JsonSerializer.Serialize(projected, AgentCommandJson.Stored);
        var restored = JsonSerializer.Deserialize<ObservedSwapTest>(stored, AgentCommandJson.Stored);
        Assert.NotNull(restored);
        Assert.Equal(stored, JsonSerializer.Serialize(restored, AgentCommandJson.Stored));
    }

    /// <summary>Checks that projection redacts a configured API key from a provider reason.</summary>
    [Fact]
    public void ProjectSwapTest_ProviderReasonWithApiKey_RedactsKey()
    {
        const string fakeApiKey = "fixture-key-67d2e348";
        var store = new AgentRunStore(null, new DriveInfoAgentRunRootProbe(), TimeProvider.System);
        string directory = Path.GetTempPath();
        var session = new AgentObservationSession(store, Guid.NewGuid().ToString("D"), directory, directory,
            TimeProvider.System, name => name == CategoryKnowledgeApiClientOptions.KeyEnvVar ? fakeApiKey : null);
        var data = CreateData($"Existing combo reason with key {fakeApiKey}.");

        var projected = session.ProjectSwapTest(data, bracketDefaulted: true, "fixture simulator version", []);
        string json = JsonSerializer.Serialize(projected, AgentCommandJson.Output);

        Assert.Contains("Existing combo reason with key", json);
        Assert.DoesNotContain(fakeApiKey, json);
    }

    private static SwapTestData CreateData(string skippedReason = "Existing combo reason.")
    {
        var firstCut = new InteractionCard("Current Removal", InteractionJob.RemoveOne, InteractionTarget.Creature,
            2, false, true, false, true);
        var secondCut = new InteractionCard("Current Counter", InteractionJob.StopSpell, InteractionTarget.Spell,
            3, false, true, false, true);
        var firstAdd = new InteractionCard("Variant Sweeper", InteractionJob.ClearBoard, InteractionTarget.Creature,
            4, false, false, false, false);
        var secondAdd = new InteractionCard("Variant Protection", InteractionJob.ProtectOwn, InteractionTarget.Artifact,
            1, true, true, true, false);
        var commander = new GoldfishCard
        {
            Name = "Fixture Commander",
            Lines = [new("Unread commander line.", GoldfishLineStatus.Unread)],
        };
        var partial = new GoldfishCard
        {
            Name = firstCut.Name,
            Lines =
            [
                new("AI-read removal line.", GoldfishLineStatus.AiRead),
                new("Unread removal line.", GoldfishLineStatus.Unread),
            ],
        };
        var approximate = new GoldfishCard
        {
            Name = secondCut.Name,
            Lines =
            [
                new("Approximate counter line.", GoldfishLineStatus.Approximate),
                new("Partly read counter line.", GoldfishLineStatus.PartlyRead)
                {
                    ApproximationReason = "The effect is modeled only for the primary target.",
                },
            ],
        };
        var lands = Enumerable.Repeat(new GoldfishCard { Name = "Island", IsLand = true }, 58).ToArray();
        var supportedCombo = new GoldfishCombo([firstCut.Name, secondCut.Name]);
        var skipped = new GoldfishSkippedCombo([firstCut.Name, "Existing Partner"], skippedReason);
        var noPayoff = new GoldfishSkippedCombo([secondCut.Name, "No Payoff Partner"], "No supported payoff.")
        {
            NoSupportedPayoff = true,
        };
        var addedSkipped = new GoldfishSkippedCombo([secondAdd.Name, "New Partner"], "Added combo reason.");
        GoldfishDeck Deck(GoldfishCard left, GoldfishCard right) => new([commander],
            [.. lands, left, right], [supportedCombo]);

        var current = new PreparedVariant("Current", [], [], Deck(partial, approximate), [skipped, noPayoff]);
        var first = new PreparedVariant("Sweeper variant", [new(firstCut.Name, firstAdd.Name)], [],
            Deck(new GoldfishCard { Name = firstAdd.Name }, approximate), [skipped, noPayoff]);
        var second = new PreparedVariant("Protection variant", [new(secondCut.Name, secondAdd.Name)], [],
            Deck(partial, new GoldfishCard { Name = secondAdd.Name }), [skipped, noPayoff, addedSkipped]);

        var report = new SwapTestReport(1, 2, Interaction(firstCut, secondCut, "Unclear current interaction"),
        [
            Variant(first, firstCut, firstAdd, secondCut, 1, 21, 31, 0.10, 0.03),
            Variant(second, secondCut, secondAdd, firstCut, 2, 22, 38, 0.16, 0.04),
        ]);
        return new(new(current, [first, second], []), report, 4, 173);
    }

    private static SwapTestVariantReport Variant(PreparedVariant variant, InteractionCard cut, InteractionCard add,
        InteractionCard retained, int number, int currentWins, int variantWins, double difference, double margin)
    {
        var answer = new SwapAnswer(SwapVerdict.NotConfirmed, [$"Reason {number}."], [$"Trade-off {number}."],
            [$"Note {number}."])
        {
            FitsYourPlan = [$"Plan fit {number}."],
        };
        var measurement = new SwapMeasurement(new(difference, margin), new(-0.5 * number, 0.13 * number),
            [(2, new(0.05 * number, 0.011 * number)), (4, new(-0.07 * number, 0.019 * number))],
            null, null, new(100, [currentWins], default), new(100, [variantWins], default))
        {
            PairedHeadline = new(new(16, 5, 15, 64), new(-0.125, 0.25))
            {
                AccessedOutcomes = new(3, 4, 8, 13),
            },
            PairedNormalPace = new(new(7, 8, 10, 75), new(-0.25, 0.125)),
        };
        return new(variant.Id, variant.Swaps, answer, new(0.08 * number, 0.021 * number), measurement,
            Interaction(add, retained, $"Unclear variant {number} interaction"))
        {
            ComboOdds = new(
                new([(9, 0.01 * number, 0.02 * number)], [$"Current tutor {number}"], [$"Excluded current tutor {number}"]),
                new([(9, 0.03 * number, 0.04 * number)], [$"Variant tutor {number}"], [$"Excluded variant tutor {number}"]),
                [[add.Name, $"Added partner {number}"]], [[cut.Name, $"Removed partner {number}"]]),
        };
    }

    private static InteractionSummary Interaction(InteractionCard first, InteractionCard second, string unclear) =>
        new([first, second], new Dictionary<InteractionJob, int> { [first.Jobs] = 1, [second.Jobs] = 1 },
            new Dictionary<InteractionTarget, int> { [first.Hits] = 1, [second.Hits] = 1 },
            first.ManaValue / 10, second.ManaValue / 10, new Dictionary<string, int>(), [unclear]);

    private static void AssertNonEmptyArrays(JsonElement json, params string[] members)
    {
        foreach (string member in members)
            Assert.True(json.GetProperty(member).GetArrayLength() > 0, $"{member} must contain fixture data.");
    }

    private static double[] NonZeroNumbers(JsonElement json, params string[] members)
    {
        var values = members.Select(member => json.GetProperty(member).GetDouble()).ToArray();
        Assert.All(values, value => Assert.NotEqual(0d, value));
        return values;
    }
}
