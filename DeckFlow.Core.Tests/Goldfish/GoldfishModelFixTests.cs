using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Regression tests for the one-deck goldfish model and shared casting policy.</summary>
public sealed class GoldfishModelFixTests
{
    /// <summary>Each owner turn after entry adds one more clue than the previous turn.</summary>
    [Fact]
    public void SoloTurnStartCountsOwnerTurnsSinceEntry()
    {
        var commander = TableModelFixTests.TurnCounter with
        {
            Effects = [.. TableModelFixTests.TurnCounter.Effects, new(EffectKind.LifeLoss, Trigger.TurnStart, 1)],
        };
        int[] totals = new int[4];
        for (int ownerTurns = 1; ownerTurns <= 3; ownerTurns++)
        {
            var game = Solo(Deck([commander], []));
            // Why: The second trigger ends the game after the requested number of owner turns.
            game.Life = ownerTurns;
            game.Play();

            Assert.Equal(ownerTurns + 1, game.Turn);
            totals[ownerTurns] = game.Player!.Clues;
        }

        Assert.Equal(new[] { 1, 2, 3 }, totals.Skip(1).Zip(totals, (current, previous) => current - previous));
    }

    /// <summary>Helpful noncreature cards remain worth casting with fractional or input-based amounts.</summary>
    [Theory]
    [InlineData(EffectKind.Investigate, 1, null, 0, 1, true)]
    [InlineData(EffectKind.Food, 1, null, 0, 1, true)]
    [InlineData(EffectKind.Blood, 1, null, 0, 1, true)]
    [InlineData(EffectKind.Treasure, 0.4, null, 0, 1, true)]
    [InlineData(EffectKind.Treasure, 0, "Lands", 1, 1, true)]
    [InlineData(EffectKind.LifeGain, 0, "Creatures", 1, 1, true)]
    [InlineData(EffectKind.LifeLoss, 1, null, 0, 1, false)]
    [InlineData(EffectKind.Investigate, 1, null, 0, 0, false)]
    [InlineData(EffectKind.Investigate, 0, null, 0, 1, false)]
    public void PolicyCastsOnlyHelpfulNoncreatures(
        EffectKind kind, double amount, string? input, int perInput, int chance, bool expectedCast)
    {
        var effect = new Effect(kind, Trigger.Resolution, GoldfishApproximation.WholeAmount((decimal)amount))
        {
            Approximation = new((decimal)amount,
                input is null ? null : Enum.Parse<GoldfishApproximationInput>(input), perInput, chance, null, null),
        };
        var artifact = Approximate(Spell("Artifact", 1) with { IsPermanent = true, Types = CardType.Artifact }, effect);
        var player = Solo(Deck([Blank], [artifact, Land, TableTestDecks.Creature("Creature", 1)])).Player!;
        player.EnterLand(2);
        player.Resolve(3);
        player.Hand.Add(1);

        Assert.True(player.Mana.Pay(artifact.CastingCost, spend: false));
        Assert.Equal(expectedCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
        Assert.Equal(expectedCast, player.Board.Any(permanent => permanent.Card == artifact));
    }

    /// <summary>A helpful rider leaves the sweeper subject to its own casting rule.</summary>
    [Theory]
    [InlineData(false, 2, false, 2)]
    [InlineData(true, 1, true, 0)]
    public void ApproximateSweeperFollowsInteractionRule(
        bool hasPressure, int ownCreatures, bool expectedCast, int expectedSurvivors)
    {
        var sweeper = Approximate(Spell("Sweeper", 1) with { IsSweeper = true, Types = CardType.Sorcery },
            new Effect(EffectKind.LifeGain, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 1, null, null) });
        var creature = TableTestDecks.Creature("Creature", 1);
        var game = new GoldfishGame(Deck([Blank], [sweeper, Land, creature, creature]), PodProfile.ForBracket(3),
            1, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.EnterLand(2);
        for (int i = 0; i < ownCreatures; i++)
        {
            player.Resolve(3 + i);
        }

        player.Hand.Add(1);
        if (hasPressure)
        {
            foreach (var rival in game.Rivals)
            {
                rival.Pressure = 3;
                rival.WinTurn = 6;
            }
        }

        Assert.Equal(hasPressure, game.CanSweep);
        Assert.Equal(ownCreatures, player.CreatureCount);
        Assert.Equal(expectedCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
        Assert.Equal(!expectedCast, player.Hand.Contains(1));
        Assert.Equal(expectedSurvivors, player.CreatureCount);
    }

    /// <summary>Only entry triggers that fire for the card being cast count toward its life loss.</summary>
    [Theory]
    [InlineData(Trigger.EntersOrAttacks, false, 2, false, 2)]
    [InlineData(Trigger.EntersOrAttacks, false, 4, true, 1)]
    [InlineData(Trigger.CommanderEntersOrAttacks, true, 2, false, 2)]
    [InlineData(Trigger.CommanderEntersOrAttacks, true, 4, true, 1)]
    [InlineData(Trigger.CommanderEntersOrAttacks, false, 2, true, 2)]
    public void CastChecksItsOwnEntryLifeLoss(Trigger trigger, bool commander, int life, bool expectedCast, int expectedLife)
    {
        var creature = Approximate(TableTestDecks.Creature("Creature", 1),
            new Effect(EffectKind.LifeLoss, trigger, 3) { Approximation = new(3, null, 0, 1, null, null) });
        var game = Solo(commander ? Deck([creature], []) : Deck([Blank], [creature]));
        game.Life = life;

        Assert.Equal(expectedCast, game.Player!.Cast(commander ? 0 : 1));
        Assert.Equal((double)expectedLife, game.Life);
    }

    /// <summary>Both approximation scenarios use the configured rival delay.</summary>
    [Fact]
    public void SoloReportScenariosUseTheRivalDelay()
    {
        var commander = Spell("Drain commander", 0) with { IsPermanent = true };
        var middle = Approximate(commander, new Effect(EffectKind.OpponentLifeLoss, Trigger.TurnStart, 5)
        {
            Approximation = new(5, null, 0, 1, 4, 6),
        });
        var options = new GoldfishOptions { Games = 100, Seed = 42, Brackets = [5], RivalDelay = 8 };

        var scenarios = Assert.Single(GoldfishSimulator.Run(DrainDeck(middle), options).Scenarios!);
        AssertScenario(4, scenarios.LowWinRate);
        AssertScenario(6, scenarios.HighWinRate);

        // Checks the expected outcome and diagnostic measurements for a model fix.
        void AssertScenario(int amount, double winRate)
        {
            var deck = DrainDeck(commander with { Effects = [new(EffectKind.OpponentLifeLoss, Trigger.TurnStart, amount)] });
            double delayed = Assert.Single(GoldfishSimulator.Run(deck, options).Pods).WinRate;
            double undelayed = Assert.Single(GoldfishSimulator.Run(deck, options with { RivalDelay = 0 }).Pods).WinRate;

            Assert.NotEqual(undelayed, delayed);
            Assert.Equal(delayed, winRate);
        }

        // Builds a drain deck with the selected modeled payoff.
        static GoldfishDeck DrainDeck(GoldfishCard card) => new([card], Enumerable.Repeat(Land, 60).ToArray(), []);
    }

    /// <summary>Approximation rolls consume their own random stream.</summary>
    [Fact]
    public void ApproximationDoesNotAdvancePolicyRandom()
    {
        var player = Solo(Deck([Blank], [])).Player!;
        var control = Solo(Deck([Blank], [])).Player!;

        player.ResolveAmount(new(1, null, 0, 0.5m, null, null), null);

        Assert.Equal(control.PolicyRandom.Next(), player.PolicyRandom.Next());
    }

    /// <summary>Input-based life loss uses the full cap for affordability.</summary>
    [Fact]
    public void InputBasedLifeLossHasMaximumOfTen()
    {
        var approximation = new GoldfishApproximation(1, GoldfishApproximationInput.Lands, 1, 1, null, null);

        Assert.Equal(10, approximation.MaximumLifeLoss);
    }

    /// <summary>A quick mana check accounts for the life payment and effect exactly once.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void QuickManaCheckAccountsForLifePaymentOnce(int life, bool expectedPayable)
    {
        var game = Solo(Deck([Blank], []));
        game.Life = life;

        Assert.Equal(expectedPayable, game.Player!.Mana.Pay(new Cost { Life = 2 }, spend: false, effectLife: 3));
        Assert.Equal((double)life, game.Life);
    }

    /// <summary>Life loss is allowed only in approximate readings.</summary>
    [Fact]
    public void ExactReadingRefusesLifeLoss()
    {
        var result = GoldfishReadingReader.Read("""
            [{"card":"Fixture","line":"Lose life.","outcome":"effects",
              "effects":[{"kind":"lifeLoss","trigger":"resolution","amount":1}]}]
            """);

        Assert.Empty(result.Readings);
        Assert.Equal("$[0].effects[0].kind: unknown effect kind.", Assert.Single(result.Errors));
    }

    /// <summary>Creates an approximate effect with the supplied estimate.</summary>
    internal static GoldfishCard Approximate(GoldfishCard card, params Effect[] effects) => card with
    {
        Effects = effects,
        EffectLineIndexes = new int[effects.Length],
        Lines = [new("Uncertain effect.", GoldfishLineStatus.Approximate) { ApproximationReason = "Estimated for the test." }],
    };

    /// <summary>Runs the model-fix fixture without opponents.</summary>
    private static GoldfishGame Solo(GoldfishDeck deck) =>
        new(deck, null, 1, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
}
