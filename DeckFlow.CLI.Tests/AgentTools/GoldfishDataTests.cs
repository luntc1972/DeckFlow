using System.Text.Json;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Checks the report data returned by one-deck Goldfish requests.</summary>
public sealed class GoldfishDataTests
{
    /// <summary>Verifies that bracket scenarios appear and effects inactive in solo play are identified.</summary>
    [Fact]
    public void OneDeckReportsBracketScenariosAndInactiveSoloEffects()
    {
        var commander = ScenarioCommander();
        var listener = Approximate("Listener", EffectWithAmounts(EffectKind.Draw, Trigger.OpponentCastsSpell, 1));
        var options = new GoldfishOptions { Games = 100, Seed = 42, Brackets = [3], RivalDelay = 8 };
        var report = GoldfishSimulator.Run(Deck(commander, listener), options);
        var withoutBounds = commander with
        {
            Effects = commander.Effects.Select(effect => effect with
            {
                Approximation = effect.Approximation! with { Low = null, High = null },
            }).ToArray(),
        };
        var normal = GoldfishSimulator.Run(Deck(withoutBounds, listener), options);
        Assert.Equal(normal.Solo.CumulativeWins, report.Solo.CumulativeWins);
        Assert.Equal(normal.Pods[0].CumulativeWins, report.Pods[0].CumulativeWins);
        Assert.Equal(new GoldfishScenarios(0, 0), Assert.Single(report.Scenarios!));

        string text = GoldfishReportText.Format(report, []);
        Assert.Contains("Bracket 3 — Scenarios — low win rate 0.0%, high win rate 0.0%.", text);
        Assert.Contains("Listener (unchecked) — Estimated for the test.", text);
        Assert.Contains("do nothing in the solo run", text);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new GoldfishData(report, [])));
        var root = json.RootElement;
        var scenarios = root.GetProperty("Pods")[0].GetProperty("Scenarios");
        Assert.Equal(0d, scenarios.GetProperty("LowWinRate").GetDouble());
        Assert.Equal(0d, scenarios.GetProperty("HighWinRate").GetDouble());
        Assert.True(root.GetProperty("OpponentCastEffectsInactiveInSolo").GetBoolean());
        var coverage = root.GetProperty("Coverage").GetProperty("Approximation");
        Assert.Equal(2, coverage.GetProperty("Approximate").GetProperty("Copies").GetInt32());
        Assert.Equal(1d, coverage.GetProperty("Approximate").GetProperty("Share").GetDouble());
    }

    /// <summary>Creates the commander used to compare bracket and solo coverage.</summary>
    private static GoldfishCard ScenarioCommander() => Approximate("Scenario Commander",
        EffectWithAmounts(EffectKind.OpponentLifeLoss, Trigger.TurnStart, 5, low: 0, high: 5),
        EffectWithAmounts(EffectKind.LifeLoss, Trigger.TurnStart, 0, low: 0, high: 10));

    /// <summary>Builds an approximate fixture effect for scenario coverage.</summary>
    private static GoldfishCard Approximate(string name, params Effect[] effects) => new()
    {
        Name = name,
        IsPermanent = true,
        IsModelled = true,
        Effects = effects,
        EffectLineIndexes = new int[effects.Length],
        Lines = [new("Uncertain effect.", GoldfishLineStatus.Approximate) { ApproximationReason = "Estimated for the test." }],
    };

    /// <summary>Returns the fixture effect with the requested amounts.</summary>
    private static Effect EffectWithAmounts(EffectKind kind, Trigger trigger, int amount, int? low = null, int? high = null) =>
        new(kind, trigger, amount) { Approximation = new(amount, null, 0, 1, low, high) };

    /// <summary>Builds the one-deck fixture from the supplied commander and cards.</summary>
    private static GoldfishDeck Deck(GoldfishCard commander, params GoldfishCard[] cards) =>
        new([commander], [.. cards, .. Enumerable.Repeat(new GoldfishCard { Name = "Blank land", IsLand = true }, 60 - cards.Length)], []);
}
