using System.Text.Json;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises reading guidance and the reporting of approximate scenario results.</summary>
public sealed class GoldfishStageDTests
{
    /// <summary>Confirms every example supplied in the reading brief is accepted.</summary>
    [Fact]
    public void EveryBriefExampleParses()
    {
        string brief = GoldfishReadingBrief.Build(Array.Empty<GoldfishCard>(), []);
        string examples = brief.Split("```", StringSplitOptions.None)[1];
        Assert.StartsWith("json", examples);
        var result = GoldfishReadingReader.Read(examples[4..]);
        Assert.Empty(result.Errors);
        Assert.Equal(10, result.Readings.Count);

        var refused = from kind in Enum.GetValues<EffectKind>()
                      from trigger in GoldfishReadingReader.Triggers
                      where GoldfishApproximationAccuracy.Classify(kind, trigger.Value) == GoldfishApproximationAccuracy.Status.Refused
                      select $"{GoldfishReadingReader.ApproximateKindName(kind)} with {trigger.Key}";
        Assert.All(refused, pair => Assert.Contains(pair, brief));
    }

    /// <summary>Counts a card as accuracy-checked only when all its approximate effects were checked.</summary>
    [Fact]
    public void ACardIsCheckedOnlyWhenAllItsApproximateEffectsAreChecked()
    {
        var exact = new GoldfishCard { Name = "Exact" };
        var checkedCard = Approximate("Checked", EffectWithAmounts(EffectKind.Draw, Trigger.TurnStart, 1));
        var mixed = Approximate("Mixed", checkedCard.Effects[0], EffectWithAmounts(EffectKind.Draw, Trigger.OpponentCastsSpell, 1));
        var partial = new GoldfishCard { Name = "Partial", Lines = [new("Unfinished line.", GoldfishLineStatus.PartlyRead)] };
        var unread = new GoldfishCard { Name = "Unread", Lines = [new("Unknown line.", GoldfishLineStatus.Unread)] };
        var coverage = Deck(exact, checkedCard, mixed, partial, unread).Coverage;
        var details = Assert.IsType<GoldfishCoverage.ApproximationDetails>(coverage.Approximation);
        Assert.Equal(new GoldfishCoverage.ReadingCount(1, 0.2), details.Exact);
        Assert.Equal(new GoldfishCoverage.ReadingCount(2, 0.4), details.Approximate);
        Assert.Equal(new GoldfishCoverage.ReadingCount(1, 0.2), details.PartlyRead);
        Assert.Equal(new GoldfishCoverage.ReadingCount(1, 0.2), details.NotRead);
        Assert.Equal(1, details.CheckedCopies);
        Assert.Equal(1, details.UncheckedCopies);
        Assert.True(details.Cards.Single(card => card.Name == "Checked").Checked);
        var mixedDetails = details.Cards.Single(card => card.Name == "Mixed");
        Assert.False(mixedDetails.Checked);
        Assert.False(Assert.Single(mixedDetails.Readings).Checked);
        Assert.True(details.RespondsToOpponentCasts);
        Assert.Equal(0.2, coverage.Share);
    }

    /// <summary>Reports a middle result even when neither alternative scenario wins.</summary>
    [Fact]
    public void TableReportsMiddleWinningOutsideBothScenarios()
    {
        var idle = Deck(new GoldfishCard { Name = "Idle" });
        var options = new TableOptions { Games = 100, Seed = 42 };
        var report = TableSimulator.Run([Deck(ScenarioCommander()), idle, idle, idle], options);
        Assert.Equal(100, report.Seats[0].Wins);
        Assert.Equal(0, report.Seats[1].Wins);
        Assert.All(report.Seats, seat => Assert.Equal(new GoldfishScenarios(0, 0), seat.Scenarios));

        string text = GoldfishTableReportText.Format(report);
        Assert.Contains("Win rate: 100.0%", text);
        Assert.Contains("Scenarios — low win rate 0.0%, high win rate 0.0%.", text);
        Assert.Contains("The truth can lie outside these scenarios", text);
        Assert.Contains("Scenario Commander (unchecked) — Estimated for the test.", text);
        Assert.Contains("1 (100.0%) exact, 0 (0.0%) approximate", text);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(report));
        var seat = json.RootElement.GetProperty("Seats")[0];
        Assert.Equal(0d, seat.GetProperty("Scenarios").GetProperty("LowWinRate").GetDouble());
        Assert.Equal(0d, seat.GetProperty("Scenarios").GetProperty("HighWinRate").GetDouble());
        var coverage = seat.GetProperty("ApproximateCoverage").GetProperty("Approximation");
        Assert.Equal(1, coverage.GetProperty("UncheckedCopies").GetInt32());
        Assert.Equal("Estimated for the test.", coverage.GetProperty("Cards")[0].GetProperty("Readings")[0].GetProperty("Reason").GetString());
        var unchanged = TableSimulator.Run([idle, idle, idle, idle], options);
        Assert.All(unchanged.Seats, result => Assert.Null(result.Scenarios));
        string unchangedJson = JsonSerializer.Serialize(unchanged);
        Assert.DoesNotContain("Scenarios", unchangedJson);
        Assert.DoesNotContain("ApproximateCoverage", unchangedJson);
        string unchangedText = GoldfishTableReportText.Format(unchanged);
        Assert.DoesNotContain("Scenarios", unchangedText);
        Assert.DoesNotContain("Nonland cards:", unchangedText);
    }

    /// <summary>Builds a commander for the supplied estimate scenario.</summary>
    private static GoldfishCard ScenarioCommander() => Approximate("Scenario Commander",
        EffectWithAmounts(EffectKind.OpponentLifeLoss, Trigger.TurnStart, 5, low: 0, high: 5),
        EffectWithAmounts(EffectKind.LifeLoss, Trigger.TurnStart, 0, low: 0, high: 10));

    /// <summary>Creates an approximate reading fixture with the selected settings.</summary>
    private static GoldfishCard Approximate(string name, params Effect[] effects) => new()
    {
        Name = name,
        IsPermanent = true,
        IsModelled = true,
        Effects = effects,
        EffectLineIndexes = new int[effects.Length],
        Lines = [new("Uncertain effect.", GoldfishLineStatus.Approximate) { ApproximationReason = "Estimated for the test." }],
    };

    /// <summary>Builds an effect with the specified amounts for its scenarios.</summary>
    private static Effect EffectWithAmounts(EffectKind kind, Trigger trigger, int amount, int? low = null, int? high = null) =>
        new(kind, trigger, amount) { Approximation = new(amount, null, 0, 1, low, high) };

    /// <summary>Creates a test deck for the stage-D estimated comparisons.</summary>
    private static GoldfishDeck Deck(GoldfishCard commander, params GoldfishCard[] cards) =>
        new([commander], [.. cards, .. Enumerable.Repeat(new GoldfishCard { Name = "Blank land", IsLand = true }, 60 - cards.Length)], []);
}
