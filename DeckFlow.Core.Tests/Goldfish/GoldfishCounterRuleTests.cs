using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the interaction of charge, counter multipliers, tap bonuses, and Warp.</summary>
public sealed class GoldfishCounterRuleTests
{
    private const string LoadingZoneText =
        "If one or more counters would be put on a creature, Spacecraft, or Planet you control, twice that many of each of those kinds of counters are put on it instead.";
    private const string BoimlerName = "Brad Boimler, Eager Ensign";
    private const string BoimlerText =
        "Lifelink\nWhenever Brad Boimler becomes tapped, until end of turn, if one or more counters would be put on a permanent you control, that many plus one of each of those kinds of counters are put on that permanent instead.";

    private static GoldfishCard LoadingZone { get; } = Assert.Single(Profile(
        Card("Loading Zone", "Enchantment", LoadingZoneText + "\nWarp {G}", "{3}{G}", 4)).Library,
        card => card.Name == "Loading Zone");

    private static GoldfishCard Boimler { get; } = ProfileBoimler("Brad Boimler");

    /// <summary>Confines the supported Warp profile to the counter-multiplier cards it models.</summary>
    [Fact]
    public void ProfilesWarpOnlyForCounterMultipliers()
    {
        Assert.Equal(2, LoadingZone.CounterMultiplier);
        Assert.True(LoadingZone.IsModelled);
        Assert.Equal(15, GoldfishPolicy.Threat(LoadingZone));
        var warpCost = Assert.IsType<Cost>(LoadingZone.WarpCost);
        Assert.True(warpCost.IsPayable);
        Assert.Equal(0, warpCost.Generic);
        Assert.Equal(new Symbol(ManaColor.Green), Assert.Single(warpCost.Symbols));
        Assert.Collection(LoadingZone.Lines,
            line => Assert.Equal(GoldfishLineStatus.Read, line.Status),
            line =>
            {
                Assert.Equal("Warp {G}", line.Text);
                Assert.Equal(GoldfishLineStatus.Read, line.Status);
            });

        var creature = Card("Warp creature", "Creature", "Warp {R}", "{3}{R}", 4) with { Power = "2", Toughness = "2" };
        var profiled = Assert.Single(Profile(creature).Library, card => card.Name == creature.Name);
        Assert.Null(profiled.WarpCost);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(profiled.Lines).Status);

        var inlineWarp = Card("Inline warp", "Enchantment", LoadingZoneText + " Warp {G}", "{3}{G}", 4);
        Assert.Null(Assert.Single(Profile(inlineWarp).Library, card => card.Name == inlineWarp.Name).WarpCost);

        var restricted = Card("Restricted", "Enchantment",
            LoadingZoneText.Replace("counters would", "+1/+1 counters would"), "{3}{G}", 4);
        Assert.Equal(1, Assert.Single(Profile(restricted).Library, card => card.Name == restricted.Name).CounterMultiplier);
    }

    /// <summary>Doubles station charge before the Warped permanent leaves at the end step.</summary>
    [Fact]
    public void WarpDoublesStationChargeAndExilesBeforeEndStepTriggers()
    {
        var player = OpenWarpPlayer();
        var ship = AddWarpStation(player);
        var crew = Assert.Single(player.Board, permanent => permanent.Creature);
        Add(player, CounterPump(Trigger.EndStep));

        PlayWarpTurn(player, 1);

        Assert.Equal(6, ship.Charge);
        Assert.Equal(1, crew.PowerCounters);
        Assert.DoesNotContain(player.Board, permanent => permanent.Card == LoadingZone);
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(1, Assert.Single(player.WarpedExile));
    }

    /// <summary>Waits for the normal casting cost and leaves the Warped card in play on recast.</summary>
    [Fact]
    public void WarpedCardWaitsForItsNormalCostAndStaysAfterRecast()
    {
        var player = OpenWarpPlayer();
        AddWarpStation(player);
        PlayWarpTurn(player, 1);

        PlayWarpTurn(player, 1);

        Assert.Equal(1, Assert.Single(player.WarpedExile));
        Assert.DoesNotContain(player.Board, permanent => permanent.Card == LoadingZone);

        player.Mana.Float(new Mana(ManaColor.Green, 4));
        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext(exileOnly: true));
        player.Mana.ClearFloating();
        PlayWarpTurn(player, 4);

        Assert.Empty(player.WarpedExile);
        Assert.DoesNotContain(1, player.Hand);
        var zone = Assert.Single(player.Board, permanent => permanent.Card == LoadingZone);
        PlayWarpTurn(player, 0);
        Assert.Contains(zone, player.Board);
    }

    /// <summary>Requires the expected counter payoff before using Warp.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarpRequiresExpectedCounters(bool temporaryCombatPump)
    {
        var player = OpenWarpPlayer();
        Add(player, TableTestDecks.Creature("Crew", 3));
        if (temporaryCombatPump)
        {
            Add(player, CounterPump(Trigger.CombatStart, temporary: true));
        }

        PlayWarpTurn(player, 1);

        Assert.Contains(1, player.Hand);
        Assert.Empty(player.WarpedExile);
        Assert.DoesNotContain(player.Board, permanent => permanent.Card == LoadingZone);
    }

    /// <summary>Chooses the normal cost ahead of Warp when both are payable.</summary>
    [Fact]
    public void FullCostTakesPriorityOverWarp()
    {
        var player = OpenWarpPlayer();
        var ship = AddWarpStation(player);

        PlayWarpTurn(player, 4);

        Assert.Equal(6, ship.Charge);
        Assert.Empty(player.WarpedExile);
        Assert.Single(player.Board, permanent => permanent.Card == LoadingZone);
    }

    /// <summary>Applies the Warped multiplier to combat-start counters.</summary>
    [Fact]
    public void WarpDoublesCombatStartCounters()
    {
        var player = OpenWarpPlayer();
        var creature = Add(player, TableTestDecks.Creature("Crew", 3));
        Add(player, CounterPump(Trigger.CombatStart));

        PlayWarpTurn(player, 1);

        Assert.Equal(2, creature.PowerCounters);
        Assert.Equal(1, Assert.Single(player.WarpedExile));
    }

    /// <summary>Keeps a removed or countered Warped card from returning unexpectedly.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovedOrCounteredWarpNeverReturns(bool countered)
    {
        GoldfishPlayer? player = null;
        GoldfishPlayer.Permanent? removed = null;
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = countered ? [[GoldfishRival.Answer.Counterspell], [], []] : [[], [], []],
            RivalRoll = _ => 0,
            CombatRoll = () =>
            {
                var active = player!;
                var zone = active.Board.SingleOrDefault(permanent => permanent.Card == LoadingZone);
                if (zone is not null)
                {
                    removed = zone;
                    active.Remove(zone);
                }

                return 0.99;
            },
        };
        var game = new GoldfishGame(Deck([Blank], [LoadingZone]), PodProfile.ForBracket(3), 1, 0, null, script);
        player = game.Player!;
        player.Open();
        var crew = Add(player, TableTestDecks.Creature("Crew", 3), entered: -1);
        Add(player, CounterPump(Trigger.CombatStart));
        PlayWarpTurn(player, 1);

        Assert.Equal(countered ? 1 : 2, crew.PowerCounters);
        Assert.Equal(!countered, removed is { Removed: true });
        Assert.DoesNotContain(1, player.Hand);
        Assert.Empty(player.WarpedExile);

        PlayWarpTurn(player, 4);

        Assert.DoesNotContain(player.Board, permanent => permanent.Card == LoadingZone);
    }

    /// <summary>Excludes a Warped card in exile from the hand-size limit.</summary>
    [Fact]
    public void WarpedCardIsOutsideTheHandSizeLimit()
    {
        var player = OpenWarpPlayer();
        AddWarpStation(player);
        PlayWarpTurn(player, 1);

        player.DiscardToHandSize();

        Assert.Equal(PodRules.HandSize, player.Hand.Count);
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(1, Assert.Single(player.WarpedExile));
        PlayWarpTurn(player, 4);
        Assert.Single(player.Board, permanent => permanent.Card == LoadingZone);
    }

    /// <summary>Preserves untapped mana for a held answer when considering Warp.</summary>
    [Fact]
    public void WarpKeepsManaUntappedForAHeldAnswer()
    {
        var decks = TableTestDecks.Create();
        var counter = TableAnswerTestDecks.Interaction("Counter target spell.", cost: "{G}");
        var forest = Land with { Name = "Forest", LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green };
        decks[0] = Deck([Blank], [LoadingZone, counter, forest]);
        var game = TableAnswerTestDecks.Game(decks);
        var seat = game.Seats[0];
        seat.OwnTurns = 4;
        var player = seat.Player;
        player.Open();
        var land = TableAnswerTestDecks.Prepare(seat, 1, 3);
        player.Hand.Add(2);
        var ship = AddWarpStation(player);
        Assert.NotNull(player.Policy.TableReserve());

        PlayWarpTurn(player, 0);

        Assert.False(land.Tapped);
        Assert.Equal(3, ship.Charge);
        Assert.Contains(1, player.Hand);
        Assert.Contains(2, player.Hand);
        Assert.Empty(player.WarpedExile);
        Assert.DoesNotContain(player.Board, permanent => permanent.Card == LoadingZone);
    }

    /// <summary>Respects an explicit casting hold when considering Warp.</summary>
    [Fact]
    public void ExplicitCastHoldStopsWarp()
    {
        var chooser = new GoldfishRecorder(new Random(1), decision =>
            decision.Kind == GoldfishDecisionKind.Cast ? GoldfishOption.HoldId : decision.DefaultId);
        var option = TableTestDecks.Creature("Other cast", 1) with { CastingCost = new Cost { Generic = 1 }, ManaValue = 1 };
        var game = new GoldfishGame(Deck([Blank], [LoadingZone, option]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, chooser: chooser);
        var player = game.Player!;
        player.Open();
        var ship = AddWarpStation(player);

        PlayWarpTurn(player, 1);

        Assert.Contains(1, player.Hand);
        Assert.Contains(2, player.Hand);
        Assert.Equal(3, ship.Charge);
        Assert.Empty(player.WarpedExile);
    }

    /// <summary>Recognizes Boimler's rule only when its subject is the card itself.</summary>
    [Theory]
    [InlineData("Brad Boimler")]
    [InlineData(BoimlerName)]
    [InlineData("this creature")]
    public void ProfilesBoimlerOnlyWhenTheSubjectIsTheCard(string subject)
    {
        var card = ProfileBoimler(subject);
        Assert.Equal(1, card.TapCounterBonus);
        Assert.Equal(2, card.Lines.Count);
        Assert.All(card.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));

        var other = ProfileBoimler("a creature you control");
        Assert.Equal(0, other.TapCounterBonus);
        Assert.Equal(GoldfishLineStatus.Unread, other.Lines[1].Status);
    }

    /// <summary>Applies stacked multipliers to station charge.</summary>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 6)]
    [InlineData(2, 12)]
    public void StationsWithStackedMultipliers(int loadingZones, int expected)
    {
        var player = loadingZones == 0 ? Player() : Player(LoadingZone);
        var ship = Add(player, Ship());
        Add(player, TableTestDecks.Creature("Crew", 3));
        for (int i = 0; i < loadingZones; i++)
        {
            Add(player, LoadingZone);
        }

        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(expected, ship.Charge);
    }

    /// <summary>Includes both current and earlier Boimler tap bonuses in station charge.</summary>
    [Theory]
    [InlineData(false, 3, 4)]
    [InlineData(true, 6, 8)]
    public void StationsWithBoimlersCurrentAndEarlierTapBonuses(bool doubles, int first, int second)
    {
        var player = Player(Boimler, LoadingZone);
        var ship = Add(player, ShipAtTier(20));
        Add(player, Boimler);
        if (doubles)
        {
            Add(player, LoadingZone);
        }

        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(first, ship.Charge);

        Add(player, TableTestDecks.Creature("Next crew", 3));
        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(second, ship.Charge - first);
    }

    /// <summary>Uses the bonus crew first when neither crew alone reaches the charge tier.</summary>
    [Fact]
    public void StationsWithBonusCrewFirstWhenNeitherCrewCanReachTheTier()
    {
        var player = Player(Boimler);
        var ship = Add(player, ShipAtTier(8));
        Add(player, TableTestDecks.Creature("Larger crew", 5));
        Add(player, Boimler);

        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(9, ship.Charge);
    }

    /// <summary>Includes the prospective tap bonus and existing charge boosts in precombat planning.</summary>
    [Fact]
    public void BeforeCombatCountsBothBoostedChargesIncludingTheProspectiveTapBonus()
    {
        var player = Player(Boimler, LoadingZone);
        var ship = Add(player, ShipAtTier(12) with { Power = 4 });
        Add(player, LoadingZone);
        Add(player, Boimler, entered: -1);
        Add(player, TableTestDecks.Creature("Larger crew", 3), entered: -1);
        player.StartOwnTurn();

        GoldfishStation.Play(player, beforeCombat: true);

        Assert.Equal(14, ship.Charge);
    }

    /// <summary>Preserves ready combat power by selecting the crew that cannot attack.</summary>
    [Fact]
    public void BeforeCombatPrefersCrewThatCannotAttackOverTapBonusCrew()
    {
        var player = Player(Boimler);
        var ship = Add(player, ShipAtTier(7));
        Add(player, Boimler, entered: -1);
        Add(player, TableTestDecks.Creature("New crew", 3));
        player.StartOwnTurn();

        GoldfishStation.Play(player, beforeCombat: true);

        Assert.Equal(6, ship.Charge);
    }

    /// <summary>Selects the smallest crew that reaches the threshold after doubling.</summary>
    [Fact]
    public void StationsWithTheSmallestCrewThatSufficesAfterDoubling()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone);
        var ship = Add(player, ShipAtTier(6));
        var large = Add(player, TableTestDecks.Creature("Large crew", 4));
        var small = Add(player, TableTestDecks.Creature("Small crew", 2));
        var sufficient = Add(player, TableTestDecks.Creature("Sufficient crew", 3));

        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(6, ship.Charge);
        Assert.True(sufficient.Tapped);
        Assert.False(large.Tapped);
        Assert.False(small.Tapped);
    }

    /// <summary>Allows supported removal to target Loading Zone.</summary>
    [Fact]
    public void RemovalCanTargetLoadingZone()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone with { Name = "Inert", CounterMultiplier = 1 });
        Assert.Null(player.RemovalTarget());
        var loadingZone = Add(player, LoadingZone);

        Assert.Same(loadingZone, player.RemovalTarget());
    }

    /// <summary>Leaves negative counter amounts unchanged by positive-counter bonuses.</summary>
    [Fact]
    public void NegativeCounterAmountIgnoresMultiplierAndTapBonus()
    {
        var player = Player(LoadingZone, Boimler);
        Add(player, LoadingZone);
        var boimler = Add(player, Boimler);
        player.Tap(boimler);

        Assert.Equal(-1, player.CounterAmount(boimler.Card, -1));
    }

    /// <summary>Retains an earned tap bonus until cleanup even when its source leaves.</summary>
    [Fact]
    public void TapBonusSurvivesRemovalAndExpiresAtEndOfTurn()
    {
        var player = Player(Boimler);
        var ship = Add(player, Ship());
        var boimler = Add(player, Boimler);

        player.Tap(boimler);
        player.Tap(boimler);
        player.RemoveFromBoard(boimler);
        player.AddCharge(ship, 1);
        Assert.Equal(2, ship.Charge);

        player.EndTurnState();
        player.AddCharge(ship, 1);
        Assert.Equal(3, ship.Charge);
    }

    /// <summary>Triggers no tap bonus from an already tapped entry and clears the old bonus next turn.</summary>
    [Fact]
    public void EnteringTappedDoesNotGrantABonusAndTurnStartClearsAnOldBonus()
    {
        var player = Player(Boimler);
        player.Resolve(1, entersTapped: true);
        var boimler = Assert.Single(player.Board);
        var ship = Add(player, Ship());
        Assert.True(boimler.Tapped);
        player.AddCharge(ship, 1);
        Assert.Equal(1, ship.Charge);

        player.StartOwnTurn();
        player.Tap(boimler);
        player.AddCharge(ship, 1);
        Assert.Equal(3, ship.Charge);

        player.StartOwnTurn();
        player.AddCharge(ship, 1);
        Assert.Equal(4, ship.Charge);
    }

    /// <summary>Combines the two distinct station taps and their bonuses with Captain America.</summary>
    [Fact]
    public void StationsTwiceWithCaptainAmericaAndAccumulatesBothBonuses()
    {
        var player = Player(Boimler, Captain);
        var first = Add(player, ShipAtTier(3));
        Add(player, Captain);
        var boimler = Add(player, Boimler);
        player.StartOwnTurn();

        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(3, first.Charge);
        Assert.False(boimler.Tapped);

        var second = Add(player, ShipAtTier(4));
        GoldfishStation.Play(player, beforeCombat: false);

        Assert.Equal(4, second.Charge);
        Assert.True(boimler.Tapped);
    }

    /// <summary>Adds Boimler's attack tap bonus only when the attacker actually taps.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void AttackingBoimlerGrantsABonusOnlyWithoutVigilance(bool vigilant, int expected)
    {
        var player = Player(Boimler);
        var boimler = Add(player, Boimler with { HasVigilance = vigilant }, entered: -1);
        var ship = Add(player, Ship());
        player.StartOwnTurn();

        double life = RivalLife(player);
        GoldfishCombat.Attack(player);
        player.AddCharge(ship, 1);

        Assert.Equal(life - 2, RivalLife(player));
        Assert.Equal(!vigilant, boimler.Tapped);
        Assert.Equal(expected, ship.Charge);
    }

    /// <summary>Applies the proliferate boost separately to each eligible counter type.</summary>
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 2)]
    [InlineData(true, true, 4)]
    public void ProliferateBoostsEachCounterKindSeparately(bool doubles, bool tapBonus, int added)
    {
        var player = Player(ShipAtTier(1), LoadingZone, Boimler);
        player.Resolve(1, charge: 1, powerCounters: 1);
        var ship = Assert.Single(player.Board);
        if (doubles)
        {
            Add(player, LoadingZone);
        }
        if (tapBonus)
        {
            player.Tap(Add(player, Boimler));
        }

        player.Proliferate();

        Assert.Equal(1 + added, ship.Charge);
        Assert.Equal(1 + added, ship.PowerCounters);
    }

    /// <summary>Doubles lasting creature power counters.</summary>
    [Theory]
    [InlineData(EffectKind.Explore, 2, 5, 6)]
    [InlineData(EffectKind.SourceCounter, 4, 7, 8)]
    [InlineData(EffectKind.CommanderCounter, 4, 7, 8)]
    [InlineData(EffectKind.Fabricate, 4, 7, 8)]
    [InlineData(EffectKind.TeamPump, 4, 7, 9)]
    public void DoublesLastingPowerCounters(EffectKind kind, int counters, int power, int toughness)
    {
        var card = TableTestDecks.Creature("Commander", 3) with { Toughness = 4 };
        var player = new GoldfishGame(Deck([card], [LoadingZone]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }).Player!;
        player.Resolve(0);
        var creature = Assert.Single(player.Board);
        Add(player, LoadingZone);
        var effect = new Effect(kind, Trigger.Resolution, 2)
        {
            Toughness = kind == EffectKind.TeamPump ? 3 : null,
        };

        GoldfishEffects.ApplyEffect(player, effect, creature, eventAmount: creature.Id);

        Assert.Equal(counters, creature.PowerCounters);
        Assert.Equal(power, GoldfishEffects.Power(player, creature));
        Assert.Equal(toughness, GoldfishEffects.Toughness(player, creature));
    }

    /// <summary>Leaves temporary pumps and continuous anthems outside counter doubling.</summary>
    [Fact]
    public void DoesNotDoubleTemporaryPumpsOrContinuousAnthems()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone);
        var creature = Add(player, TableTestDecks.Creature("Creature", 3) with { Toughness = 4 });
        var anthem = new Effect(EffectKind.TeamPump, Trigger.Continuous, 1) { Toughness = 2 };
        Add(player, Spell("Anthem", 0) with { IsPermanent = true, Effects = [anthem] });
        Assert.Equal(4, GoldfishEffects.Power(player, creature));
        Assert.Equal(6, GoldfishEffects.Toughness(player, creature));

        var pump = new Effect(EffectKind.TeamPump, Trigger.Resolution, 2, UntilEndOfTurn: true) { Toughness = 3 };
        GoldfishEffects.ApplyEffect(player, pump, creature);

        Assert.Equal(0, creature.PowerCounters);
        Assert.Equal(6, GoldfishEffects.Power(player, creature));
        Assert.Equal(9, GoldfishEffects.Toughness(player, creature));
    }

    /// <summary>Boosts printed entry charge once and predicts the resulting tiers.</summary>
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 3)]
    public void BoostsTotalPrintedEntryChargeOnceAndPredictsThresholds(bool doubles, int expected)
    {
        var effect = new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
        {
            Approximation = new(1, null, 0, 1, null, null),
            MinimumCharge = expected,
        };
        var ship = Ship() with { SpacecraftEntryCharge = 1, Effects = [effect] };
        var player = Player(ship, LoadingZone, Boimler);
        Add(player, Spell("Entry bonus", 0) with { IsPermanent = true, SpacecraftEntryCharge = 1 });
        int? prediction = null;
        Assert.False(player.FiresOnEntry(ship, effect, ref prediction, isCommander: false));
        Assert.Equal(2, prediction);
        if (doubles)
        {
            Add(player, LoadingZone);
        }
        else
        {
            player.Tap(Add(player, Boimler));
        }

        prediction = null;
        Assert.True(player.FiresOnEntry(ship, effect, ref prediction, isCommander: false));
        player.Resolve(1);

        Assert.Equal(expected, prediction);
        Assert.Equal(expected, Assert.Single(player.Board, permanent => permanent.Card == ship).Charge);
    }

    /// <summary>Combines deployed and printed entry counters under the supported boost.</summary>
    [Fact]
    public void BoostsDeployedCountersAndCombinesDeployedAndPrintedCharge()
    {
        var ship = Ship() with { SpacecraftEntryCharge = 1 };
        var crew = TableTestDecks.Creature("Deployed creature", 2);
        var player = Player(ship, crew, LoadingZone, Boimler);
        Add(player, LoadingZone);
        player.Tap(Add(player, Boimler));

        player.Resolve(1, charge: 1, powerCounters: 2);
        player.Resolve(2, powerCounters: 2);

        var deployedShip = Assert.Single(player.Board, permanent => permanent.Card == ship);
        var deployedCrew = Assert.Single(player.Board, permanent => permanent.Card == crew);
        Assert.Equal(6, deployedShip.Charge);
        Assert.Equal(6, deployedShip.PowerCounters);
        Assert.Equal(6, deployedCrew.PowerCounters);
        Assert.Equal(8, GoldfishEffects.Power(player, deployedCrew));
        Assert.Equal(8, GoldfishEffects.Toughness(player, deployedCrew));
    }

    /// <summary>Doubles charge on a Spacecraft that has no station profile.</summary>
    [Fact]
    public void DoublesChargeOnSpacecraftWithoutAStationProfile()
    {
        var ship = Ship() with { Station = null };
        var player = Player(ship, LoadingZone);
        Add(player, LoadingZone);

        player.Resolve(1, charge: 2);

        Assert.Equal(4, Assert.Single(player.Board, permanent => permanent.Card == ship).Charge);
    }

    /// <summary>Applies entry counter boosts to a copy that enters attacking.</summary>
    [Fact]
    public void ACopyEnteringAttackingGetsBoostedEntryCharge()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone);
        var original = Add(player, Ship());
        Add(player, Spell("Entry bonus", 0) with { IsPermanent = true, SpacecraftEntryCharge = 1 });

        var copy = player.CopyAttacking(original);

        Assert.Equal(2, copy.Charge);
    }

    /// <summary>Keeps Loading Zone from doubling its own entry charge.</summary>
    [Fact]
    public void LoadingZoneDoesNotDoubleItsOwnEntryCounters()
    {
        var creatureZone = LoadingZone with { IsCreature = true, Types = CardType.Creature | CardType.Enchantment };
        var player = Player(creatureZone);

        player.Resolve(1, powerCounters: 2);

        Assert.Equal(2, Assert.Single(player.Board).PowerCounters);
    }

    /// <summary>Adds only the tap bonus for self-charge on a noncreature outside the Spacecraft type.</summary>
    [Fact]
    public void SelfChargeOnANoncreatureNonSpacecraftGetsOnlyTheTapBonus()
    {
        var charge = new Effect(EffectKind.Charge, Trigger.Resolution, 2);
        var artifact = Spell("Charging artifact", 0) with { Types = CardType.Artifact, IsPermanent = true, Effects = [charge] };
        var player = Player(artifact, LoadingZone, Boimler);
        Add(player, LoadingZone);

        player.Resolve(1);
        Assert.Equal(2, Assert.Single(player.Board, permanent => permanent.Card == artifact).Charge);

        player.Tap(Add(player, Boimler));
        var charged = Add(player, artifact);
        GoldfishEffects.Apply(player, artifact, Trigger.Resolution, charged);
        Assert.Equal(3, charged.Charge);
    }

    /// <summary>Leaves infect's negative counters outside the defender's Loading Zone boost.</summary>
    [Fact]
    public void InfectDamageIgnoresTheDefendersLoadingZone()
    {
        var game = new TableGame(TableTestDecks.Create(LoadingZone), 7, 0, [2, 0, 3, 1]);
        game.Run(default, seat =>
        {
            if (game.Turn != 2)
            {
                return;
            }

            var defender = game.Seats[2];
            defender.Poison = 8;
            defender.Player.Resolve(0);
            var blocker = Add(defender.Player, TableTestDecks.Creature("Blocker", 1) with { Toughness = 5 });
            var infect = new Effect(EffectKind.Infect, Trigger.Continuous, 1);
            var attacker = Add(seat.Player, TableTestDecks.Creature("Attacker", 2, infect));

            TableCombat.Attack(game, seat, [attacker]);

            Assert.Equal(-2, blocker.PowerCounters);
            Assert.Equal(3, GoldfishEffects.Toughness(defender.Player, blocker));
            Assert.Equal(8, defender.Poison);
        });
        Assert.True(game.Turn >= 2);
    }

    /// <summary>Caps repeated doubling without reducing a larger starting input.</summary>
    [Fact]
    public void RepeatedDoublingCapsCountersWithoutReducingALargerInput()
    {
        var player = Player(LoadingZone);
        var ship = Add(player, Ship());
        for (int i = 0; i < 40; i++)
        {
            Add(player, LoadingZone);
        }

        player.AddCharge(ship, 1);
        Assert.Equal(1000, ship.Charge);

        player.AddCharge(ship, 1001);
        Assert.Equal(2001, ship.Charge);
    }

    /// <summary>Keeps each tap bonus with its controller in a four-player table.</summary>
    [Fact]
    public void FourDeckGameKeepsTapBonusesWithTheirOwnPlayer()
    {
        var decks = TableTestDecks.Create(Boimler);
        decks[0] = Deck([Boimler], []);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var owner = seat.Player;
            var other = game.Seats[0].Player;
            var ownerShip = Add(owner, Ship());
            var otherShip = Add(other, Ship());
            owner.Resolve(0);
            owner.Tap(Assert.Single(owner.Board, permanent => permanent.Card == Boimler));

            owner.AddCharge(ownerShip, 1);
            other.AddCharge(otherShip, 1);

            Assert.Equal(2, ownerShip.Charge);
            Assert.Equal(1, otherShip.Charge);
        });
        Assert.True(game.Turn >= 1);
    }

    private const string CombatCounterText =
        "At the beginning of combat on your turn, put X +1/+1 counters on each creature you control";
    private static GoldfishCard Ouroboroid { get; } = ProfileCombatCounters(
        "Ouroboroid", CombatCounterText + ", where X is this creature's power.");

    /// <summary>Recognizes the combat counter effect that scales with its source's power.</summary>
    [Theory]
    [InlineData("Ouroboroid", "this creature's power", true, GoldfishLineStatus.Read)]
    [InlineData("Ouroboroid", "the number of lands you control", false, GoldfishLineStatus.PartlyRead)]
    [InlineData("Example, the Winding", "Example, the Winding’s power", true, GoldfishLineStatus.Read)]
    [InlineData("Example, the Winding", "Example's power", true, GoldfishLineStatus.Read)]
    public void ProfilesCombatCounterPower(string name, string definition, bool fromSourcePower, GoldfishLineStatus status)
    {
        var card = ProfileCombatCounters(name, CombatCounterText + ", where X is " + definition + ".");
        var effect = Assert.Single(card.Effects);
        Assert.Equal(EffectKind.TeamPump, effect.Kind);
        Assert.Equal(Trigger.CombatStart, effect.Trigger);
        Assert.Equal(2, effect.Amount);
        Assert.Equal(fromSourcePower, effect.AmountFromSourcePower);
        Assert.Equal(status, Assert.Single(card.Lines).Status);
    }

    /// <summary>Recognizes the supported combat effect that adds a fixed number of counters.</summary>
    [Fact]
    public void ProfilesFixedCombatCounters()
    {
        var card = ProfileCombatCounters("Example", CombatCounterText.Replace("put X ", "put two ") + ".");
        Assert.Equal(new Effect(EffectKind.TeamPump, Trigger.CombatStart, 2), Assert.Single(card.Effects));
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
    }

    /// <summary>Demonstrates Ouroboroid's power growth across three combats.</summary>
    [Fact]
    public void OuroboroidDoublesItsPowerAcrossThreeCombats()
    {
        var player = Player();
        var source = Add(player, Ouroboroid);

        Assert.Equal(1, GoldfishEffects.Power(player, source));
        Assert.Equal(3, GoldfishEffects.Toughness(player, source));
        foreach ((int power, int toughness) in new[] { (2, 4), (4, 6), (8, 10) })
        {
            GoldfishCombat.Attack(player);
            Assert.Equal(power, GoldfishEffects.Power(player, source));
            Assert.Equal(toughness, GoldfishEffects.Toughness(player, source));
        }
    }

    /// <summary>Places equal counters on each creature present at the start of that combat.</summary>
    [Fact]
    public void OuroboroidPutsTheSameCountersOnCreaturesPresentAtEachCombat()
    {
        var player = Player();
        var source = Add(player, Ouroboroid);
        var creature = Add(player, TableTestDecks.Creature("Creature", 3));
        var noncreature = Add(player, Spell("Artifact", 0) with { IsPermanent = true, Types = CardType.Artifact });
        var unchargedShip = Add(player, Ship());
        var chargedShip = Add(player, Ship());
        chargedShip.Charge = 5;

        player.Fire(Trigger.CombatStart);

        Assert.Equal(1, source.PowerCounters);
        Assert.Equal(1, creature.PowerCounters);
        Assert.Equal(1, chargedShip.PowerCounters);
        var lateCreature = Add(player, TableTestDecks.Creature("Late creature", 2));

        player.Fire(Trigger.CombatStart);

        Assert.Equal(3, source.PowerCounters);
        Assert.Equal(3, creature.PowerCounters);
        Assert.Equal(3, chargedShip.PowerCounters);
        Assert.Equal(2, lateCreature.PowerCounters);
        Assert.Equal(0, noncreature.PowerCounters);
        Assert.Equal(0, unchargedShip.PowerCounters);
    }

    /// <summary>Applies the active multiplier to Ouroboroid's counters.</summary>
    [Fact]
    public void OuroboroidCountersUseTheCounterMultiplier()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone);
        var source = Add(player, Ouroboroid);

        Assert.Equal(1, GoldfishEffects.Power(player, source));
        player.Fire(Trigger.CombatStart);
        Assert.Equal(3, GoldfishEffects.Power(player, source));
        player.Fire(Trigger.CombatStart);
        Assert.Equal(9, GoldfishEffects.Power(player, source));
    }

    /// <summary>Includes the earned tap bonus in Ouroboroid's counter placement.</summary>
    [Fact]
    public void OuroboroidCountersUseTheTapBonus()
    {
        var player = Player(Boimler);
        var source = Add(player, Ouroboroid);
        var boimler = Add(player, Boimler);
        player.Tap(boimler);

        player.Fire(Trigger.CombatStart);

        Assert.Equal(2, source.PowerCounters);
        Assert.Equal(2, boimler.PowerCounters);
    }

    /// <summary>Uses current power including anthems and temporary bonuses for Ouroboroid.</summary>
    [Fact]
    public void OuroboroidCountsAnthemsAndTemporaryPower()
    {
        var player = Player();
        var source = Add(player, Ouroboroid);
        var anthem = new Effect(EffectKind.TeamPump, Trigger.Continuous, 2);
        Add(player, Spell("Anthem", 0) with { IsPermanent = true, Effects = [anthem] });
        var pump = new Effect(EffectKind.TeamPump, Trigger.Resolution, 3, UntilEndOfTurn: true);
        GoldfishEffects.ApplyEffect(player, pump, source);

        player.Fire(Trigger.CombatStart);

        Assert.Equal(6, source.PowerCounters);
    }

    /// <summary>Recomputes power for the second Ouroboroid after the first resolves.</summary>
    [Fact]
    public void TheSecondOuroboroidUsesPowerAfterTheFirstResolves()
    {
        var player = Player();
        var first = Add(player, Ouroboroid);
        var second = Add(player, Ouroboroid);
        GoldfishEffects.AddPowerCounters(player, second, 1);

        player.Fire(Trigger.CombatStart);

        Assert.Equal(4, first.PowerCounters);
        Assert.Equal(5, second.PowerCounters);
    }

    /// <summary>Skips Ouroboroid counter placement when its source is absent or its power is nonpositive.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void OuroboroidGivesNoCountersWithNonpositivePowerOrAnAbsentSource(int power, bool absent)
    {
        var player = Player(Boimler);
        var recipient = Add(player, Boimler);
        player.Tap(recipient);
        var source = Add(player, Ouroboroid with { Power = power });
        if (absent)
        {
            Assert.True(player.Board.Remove(source));
        }

        GoldfishEffects.ApplyEffect(player, Assert.Single(Ouroboroid.Effects), source);

        Assert.Equal(0, source.PowerCounters);
        Assert.Equal(0, recipient.PowerCounters);
    }

    /// <summary>Keeps Ouroboroid's combat growth within the counter limit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OuroboroidGrowthStaysWithinTheCounterLimitEachCombat(bool doubles)
    {
        var player = doubles ? Player(LoadingZone) : Player();
        if (doubles)
        {
            Add(player, LoadingZone);
        }

        int multiplier = doubles ? 2 : 1;
        var source = Add(player, Ouroboroid);
        int expectedPower = 1;
        for (int turn = 0; turn < PodRules.TurnLimit; turn++)
        {
            expectedPower += Math.Min(1000, expectedPower * multiplier);
            player.Fire(Trigger.CombatStart);
            Assert.Equal(expectedPower, GoldfishEffects.Power(player, source));
            Assert.InRange(source.PowerCounters, 0, (turn + 1) * 1000);
        }
    }

    /// <summary>Resolves Ouroboroid's ability at the proper time in a table turn.</summary>
    [Fact]
    public void FourDeckTurnResolvesOuroboroidAtCombatStart()
    {
        var decks = TableTestDecks.Create(Ouroboroid);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1]);
        GoldfishPlayer.Permanent? source = null;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                var player = seat.Player;
                source = Add(player, Ouroboroid);
                player.PlayOwnTurn();
            }
        });

        Assert.NotNull(source);
        Assert.Equal(1, source.PowerCounters);
    }

    /// <summary>Profiles an Oracle fixture with a combat-start counter ability.</summary>
    private static GoldfishCard ProfileCombatCounters(string name, string text) =>
        Assert.Single(Profile(Card(name, "Creature — Wurm", text, "{2}{G}{G}", 4) with
        { Power = "1", Toughness = "3" }).Library, card => card.Name == name);

    /// <summary>Starts a player with the specified Warp and counter fixture.</summary>
    private static GoldfishPlayer OpenWarpPlayer()
    {
        var player = Player(LoadingZone);
        player.Open();
        return player;
    }

    /// <summary>Places a station permanent for the Warp tests.</summary>
    private static GoldfishPlayer.Permanent AddWarpStation(GoldfishPlayer player)
    {
        Add(player, TableTestDecks.Creature("Crew", 3));
        return Add(player, Ship());
    }

    /// <summary>Creates a counter-pump effect for the fixture.</summary>
    private static GoldfishCard CounterPump(Trigger trigger, bool temporary = false) =>
        Spell("Counter pump", 0) with
        {
            IsPermanent = true,
            Effects = [new Effect(EffectKind.TeamPump, trigger, 1) { UntilEndOfTurn = temporary }],
        };

    /// <summary>Runs a scripted turn through the Warp decision and cleanup.</summary>
    private static void PlayWarpTurn(GoldfishPlayer player, int greenMana)
    {
        player.BeginTriggerTurn();
        player.StartOwnTurn();
        PlayWithTemporaryLands(player, ManaColor.Green, greenMana);
        player.EndTurnState();
        player.Mana.ClearFloating();
    }

    /// <summary>Profiles Boimler using the supplied Oracle wording.</summary>
    private static GoldfishCard ProfileBoimler(string subject) => Assert.Single(Profile(
        Card(BoimlerName, "Legendary Creature — Human", BoimlerText.Replace("Whenever Brad Boimler", "Whenever " + subject),
            "{1}{W}", 2) with
        { Power = "2", Toughness = "2" }).Library, card => card.Name == BoimlerName);

    /// <summary>Places a Spacecraft with the requested starting charge.</summary>
    private static GoldfishCard ShipAtTier(int tier) => Ship() with { Station = new StationProfile([tier], tier) };
}
