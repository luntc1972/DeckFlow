using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishModelFixTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Regression tests for one-deck timing and shared casting policy.</summary>
public sealed class GoldfishRegressionTests
{
    /// <summary>Rival-turn entry starts counting on the next owner turn.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(1)]
    [InlineData(0)]
    public void RivalTurnEntryCountsSubsequentOwnerTurns(int playerSeat)
    {
        var counter = TableModelFixTests.TurnCounter with
        {
            CastingCost = Blank.CastingCost,
            Effects = [.. TableModelFixTests.TurnCounter.Effects, new(EffectKind.LifeLoss, Trigger.TurnStart, 1)],
        };
        var deck = Deck([Blank], [counter]);
        var totals = new int[4];
        for (int ownerTurns = 1; ownerTurns <= 3; ownerTurns++)
        {
            GoldfishGame? game = null;
            bool entered = false;
            // Why: The rival's scripted draw roll places the permanent during its turn.
            game = new GoldfishGame(deck, PodProfile.ForBracket(3), 1, 0, null, Script with
            {
                PlayerSeat = playerSeat,
                RivalRoll = seat =>
                {
                    if (seat == 0 && game is { Turn: 2, Player: { } player } && !entered)
                    {
                        entered = true;
                        player.Resolve(1);
                    }

                    return 0.99;
                },
            });
            // Why: The life-loss trigger ends the game after the requested number of turns with the counter.
            game.Life = ownerTurns;
            game.Play();

            Assert.True(entered);
            Assert.Equal(ownerTurns + (playerSeat == 0 ? 2 : 1), game.Turn);
            totals[ownerTurns] = game.Player!.Clues;
        }

        Assert.Equal(new[] { 1, 2, 3 }, totals.Skip(1).Zip(totals, (current, previous) => current - previous));
    }

    /// <summary>A rival spell uses the number of owner turns already started when it is cast.</summary>
    [Theory]
    [InlineData(3, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void RivalCastDoesNotCountAnOwnerTurnThatHasYetToStart(int playerSeat, int expectedClues)
    {
        var turnCounter = TableModelFixTests.TurnCounter;
        var counter = Approximate(turnCounter, turnCounter.Effects[0] with { Trigger = Trigger.OpponentCastsSpell });
        var game = new GoldfishGame(Deck([counter], []), PodProfile.ForBracket(3), 1, 0, null, Script with
        {
            PlayerSeat = playerSeat,
            RivalWinTurn = 2,
        });

        game.Play();

        Assert.Equal(2, game.Turn);
        var player = game.Player!;
        Assert.Single(player.Board, permanent => permanent.Card == counter);
        Assert.Equal(expectedClues, player.Clues);
    }

    /// <summary>A simplified effect must have a positive chance and a potentially positive amount to justify a cast.</summary>
    [Theory]
    [InlineData(EffectKind.Draw, 0, 1, false)]
    [InlineData(EffectKind.Draw, 1, 0, false)]
    [InlineData(EffectKind.Draw, 0.5, 1, true)]
    [InlineData(EffectKind.Tokens, 0, 1, false)]
    [InlineData(EffectKind.Tokens, 1, 0, false)]
    [InlineData(EffectKind.Tokens, 0.5, 1, true)]
    [InlineData(EffectKind.OpponentLifeLoss, 0, 1, false)]
    [InlineData(EffectKind.OpponentLifeLoss, 1, 0, false)]
    [InlineData(EffectKind.OpponentLifeLoss, 0.5, 1, true)]
    [InlineData(EffectKind.TargetOpponentLifeLoss, 0, 1, false)]
    [InlineData(EffectKind.TargetOpponentLifeLoss, 1, 0, false)]
    [InlineData(EffectKind.TargetOpponentLifeLoss, 0.5, 1, true)]
    [InlineData(EffectKind.TeamPump, 0, 1, false)]
    [InlineData(EffectKind.TeamPump, 1, 0, false)]
    [InlineData(EffectKind.TeamPump, 0.5, 1, true)]
    [InlineData(EffectKind.Treasure, 0, 1, false)]
    [InlineData(EffectKind.Treasure, 1, 0, false)]
    [InlineData(EffectKind.Treasure, 0.5, 1, true)]
    [InlineData(EffectKind.LifeGain, 0, 1, false)]
    [InlineData(EffectKind.LifeGain, 1, 0, false)]
    [InlineData(EffectKind.LifeGain, 0.5, 1, true)]
    public void PolicyUsesSimplifiedEffectChanceAndAmount(
        EffectKind kind, double chance, int baseAmount, bool expectedCast)
    {
        // Why: Keep the nominal amount positive so scoring must check the approximation.
        var effect = new Effect(kind, Trigger.Resolution, 1)
        {
            Approximation = new(baseAmount, null, 0, (decimal)chance, null, null),
        };
        var card = Approximate(Spell("Simplified spell", 0), effect);

        AssertPolicyCast(Deck([Blank], [card]), expectedCast);
    }

    /// <summary>A working clue effect still justifies casting a spell with a dead draw effect.</summary>
    [Fact]
    public void WorkingClueEffectJustifiesCast()
    {
        var card = Approximate(Spell("Clue spell", 0),
            new Effect(EffectKind.Draw, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 0, null, null) },
            new Effect(EffectKind.Investigate, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 1, null, null) });

        var player = AssertPolicyCast(Deck([Blank], [card]), expectedCast: true);
        Assert.Equal(1, player.Clues);
    }

    /// <summary>The low scenario excludes a draw spell whose low amount is zero.</summary>
    [Fact]
    public void LowScenarioDoesNotCastZeroDraw()
    {
        var card = Approximate(Spell("Variable draw", 0),
            new Effect(EffectKind.Draw, Trigger.Resolution, 1) { Approximation = new(1, null, 0, 1, 0, 2) });
        var deck = GoldfishScenarios.WithAmounts(Deck([Blank], [card]), low: true);

        AssertPolicyCast(deck, expectedCast: false);
    }

    /// <summary>Exact effects keep their existing score and threat.</summary>
    [Fact]
    public void ExactEffectsKeepScoreAndThreat()
    {
        var drain = Spell("Exact drain", 0) with { Effects = [new(EffectKind.OpponentLifeLoss, Trigger.Resolution, 1)] };
        var draw = drain with { Effects = [.. drain.Effects, new(EffectKind.Draw, Trigger.Resolution, 1)] };
        var policy = Solo(Deck([Blank], [drain, draw])).Player!.Policy;

        Assert.Equal(15, GoldfishPolicy.Threat(drain));
        Assert.Equal(15, policy.Score(1, drain));
        Assert.Equal(15, GoldfishPolicy.Threat(draw));
        Assert.Equal(500, policy.Score(2, draw));
    }

    /// <summary>Charge supplied by the Spacecraft or another permanent can make entry lethal.</summary>
    [Theory]
    [InlineData(1, 0, 3, false, 3)]
    [InlineData(1, 0, 4, true, 1)]
    [InlineData(0, 1, 3, false, 3)]
    [InlineData(0, 1, 4, true, 1)]
    [InlineData(0, 0, 3, true, 3)]
    public void FirstChargeLossIsCheckedBeforeCasting(
        int ownCharge, int otherCharge, int life, bool expectedCast, int expectedLife)
    {
        var ship = EntryLoss(Spell("First-charge Spacecraft", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact | CardType.Spacecraft,
            Station = new([2], null),
            SpacecraftEntryCharge = ownCharge,
        }, Trigger.FirstCharge);
        var source = Spell("Charge source", 0) with { IsPermanent = true, SpacecraftEntryCharge = otherCharge };
        var game = Solo(Deck([Blank], [ship, source]));
        game.Player!.Resolve(2);

        AssertEntryCast(game, life, expectedCast, expectedLife);
    }

    /// <summary>A Spacecraft that enters at its creature tier can trigger its own creature-entry loss.</summary>
    [Theory]
    [InlineData(2, 3, false, 3)]
    [InlineData(2, 4, true, 1)]
    [InlineData(1, 3, true, 3)]
    public void SpacecraftCreatureEntryLossIsCheckedBeforeCasting(
        int charge, int life, bool expectedCast, int expectedLife)
    {
        var ship = EntryLoss(Spell("Creature-tier Spacecraft", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact | CardType.Spacecraft,
            Station = new([2], 2),
            SpacecraftEntryCharge = charge,
        }, Trigger.CreatureEnters);

        AssertEntryCast(Solo(Deck([Blank], [ship])), life, expectedCast, expectedLife);
    }

    /// <summary>Life-loss tiers only affect casting once the entry charge reaches the minimum.</summary>
    [Theory]
    [InlineData(Trigger.Resolution, 0, 3, true, 3)]
    [InlineData(Trigger.EntersOrAttacks, 0, 3, true, 3)]
    [InlineData(Trigger.EntersAndUpkeep, 0, 3, true, 3)]
    [InlineData(Trigger.CreatureEnters, 2, 3, true, 3)]
    [InlineData(Trigger.FirstCharge, 2, 3, true, 3)]
    [InlineData(Trigger.Resolution, 3, 3, false, 3)]
    [InlineData(Trigger.Resolution, 3, 4, true, 1)]
    [InlineData(Trigger.EntersOrAttacks, 3, 3, false, 3)]
    [InlineData(Trigger.EntersOrAttacks, 3, 4, true, 1)]
    [InlineData(Trigger.EntersAndUpkeep, 3, 3, false, 3)]
    [InlineData(Trigger.EntersAndUpkeep, 3, 4, true, 1)]
    [InlineData(Trigger.CreatureEnters, 4, 3, false, 3)]
    [InlineData(Trigger.CreatureEnters, 4, 4, true, 1)]
    [InlineData(Trigger.FirstCharge, 4, 3, false, 3)]
    [InlineData(Trigger.FirstCharge, 4, 4, true, 1)]
    public void SpacecraftEntryLifeLossRespectsMinimumCharge(
        Trigger trigger, int charge, int life, bool expectedCast, int expectedLife)
    {
        var ship = Approximate(Spell("Spacecraft", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact | CardType.Spacecraft,
            Station = new([2, 3], 2),
            SpacecraftEntryCharge = charge,
        }, new Effect(EffectKind.LifeLoss, trigger, 3)
        {
            MinimumCharge = 3,
            Approximation = new(3, null, 0, 1, null, null),
        });

        AssertEntryCast(Solo(Deck([Blank], [ship])), life, expectedCast, expectedLife);
    }

    /// <summary>A token created before its owner's turn ages only when that owner takes a turn.</summary>
    [Fact]
    public void RivalTurnTokenCountsZeroThenOneOwnerTurn()
    {
        var age = new GoldfishApproximation(0, GoldfishApproximationInput.TurnsInPlay, 1, 1, null, null);
        var ages = new List<int>();
        GoldfishPlayer.Permanent? token = null;
        GoldfishGame? game = null;
        game = new GoldfishGame(Deck([Blank], []), PodProfile.ForBracket(3), 1, 0, null, Script with
        {
            PlayerSeat = 1,
            RivalRoll = seat =>
            {
                if (game is { Turn: 2, Player: { } player })
                {
                    if (seat == 0 && token is null)
                    {
                        token = GoldfishEffects.CreateToken(player, 1);
                        ages.Add(player.ResolveAmount(age, token));
                    }
                    else if (seat == 1 && token is not null && ages.Count == 1)
                    {
                        ages.Add(player.ResolveAmount(age, token));
                    }
                }

                return .99;
            },
        });

        game.Play();

        Assert.Equal([0, 1], ages);
    }

    /// <summary>Simplified rolls use a separate seed from the one-deck shuffle.</summary>
    [Fact]
    public void OneDeckSimplifiedRollsUseTheirOwnStream()
    {
        const int seed = 17;
        const int number = 2;
        const int count = 32;
        var approximation = new GoldfishApproximation(1, null, 0, .5m, null, null);
        var player = new GoldfishGame(Deck([Blank], []), null, seed, number, null).Player!;
        var actual = Enumerable.Range(0, count).Select(_ => player.ResolveAmount(approximation, null)).ToArray();

        Assert.Equal(Rolls(7), actual);
        Assert.False(Rolls(0).SequenceEqual(actual));

        // Provides the deterministic rolls for the regression scenario.
        int[] Rolls(int stream)
        {
            var random = PodRules.Stream(seed, number, stream);
            return Enumerable.Range(0, count).Select(_ => approximation.Resolve(0, random)).ToArray();
        }
    }

    /// <summary>An enters-or-attacks effect on a nonpermanent spell applies at resolution.</summary>
    [Theory]
    [InlineData(3, false, 3)]
    [InlineData(4, true, 1)]
    public void NonpermanentEntersOrAttacksLossIsCheckedBeforeCasting(int life, bool expectedCast, int expectedLife)
    {
        var card = EntryLoss(Spell("Life-loss spell", 0) with { Types = CardType.Sorcery }, Trigger.EntersOrAttacks);

        AssertEntryCast(Solo(Deck([Blank], [card])), life, expectedCast, expectedLife);
    }

    /// <summary>Large input-based effects resolve to at most ten.</summary>
    [Fact]
    public void ApproximationCapsResolvedAmountAtTen()
    {
        var approximation = new GoldfishApproximation(5, GoldfishApproximationInput.Lands, 3, 1, null, null);

        Assert.Equal(10, approximation.Resolve(4, new Random(1)));
    }

    /// <summary>A lethal commander is passed over for a safe lower-ranked cast.</summary>
    [Fact]
    public void PolicyPassesOverLethalCommanderForSafeSpell()
    {
        var commander = EntryLoss(TableTestDecks.Creature("Lethal commander", 1), Trigger.CommanderEntersOrAttacks);
        var safe = Spell("Safe draw", 0) with { Effects = [new(EffectKind.Draw, Trigger.Resolution, 1)] };
        var game = Solo(Deck([commander], [safe]));
        game.Life = 3;
        var player = game.Player!;
        player.Open();
        player.Hand.Clear();
        player.Hand.AddRange([0, 1]);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.DoesNotContain(1, player.Hand);
        Assert.Contains(0, player.Hand);
        // Why: The mana check can reject the commander even if the policy considers it eligible.
        Assert.False(player.Policy.WantsFreeCast(0, commander, out _));
        Assert.False(player.CommanderInPlay[0]);
        Assert.Equal(3d, game.Life);
    }

    private static GoldfishScript Script => new()
    {
        KeepDeckOrder = true,
        KeepOpeningHand = true,
        RivalAnswers = [[], [], []],
        RivalRoll = _ => 0.99,
        RivalWinTurn = 20,
    };

    /// <summary>Runs the named solo scenario with the supplied script.</summary>
    private static GoldfishGame Solo(GoldfishDeck deck) => new(deck, null, 1, 0, null, Script);

    /// <summary>Checks whether the normal casting policy cast the expected card.</summary>
    private static GoldfishPlayer AssertPolicyCast(GoldfishDeck deck, bool expectedCast)
    {
        var player = Solo(deck).Player!;
        player.Open();
        Assert.Equal(expectedCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
        Assert.Equal(!expectedCast, player.Hand.Contains(1));
        return player;
    }

    /// <summary>Reads the loss attributed to the card's entry effect.</summary>
    private static GoldfishCard EntryLoss(GoldfishCard card, Trigger trigger) =>
        Approximate(card, new Effect(EffectKind.LifeLoss, trigger, 3) { Approximation = new(3, null, 0, 1, null, null) });

    /// <summary>Checks the result when the card is cast through its entry path.</summary>
    private static void AssertEntryCast(GoldfishGame game, int life, bool expectedCast, int expectedLife)
    {
        game.Life = life;
        Assert.Equal(expectedCast, game.Player!.Cast(1));
        Assert.Equal((double)expectedLife, game.Life);
    }
}
