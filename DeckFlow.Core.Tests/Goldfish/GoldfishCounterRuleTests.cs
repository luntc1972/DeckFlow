using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardRuleTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;

namespace DeckFlow.Core.Tests.Goldfish;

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

    [Fact]
    public void ProfilesLoadingZoneAndLeavesWarpUnread()
    {
        Assert.Equal(2, LoadingZone.CounterMultiplier);
        Assert.True(LoadingZone.IsModelled);
        Assert.Equal(15, GoldfishPolicy.Threat(LoadingZone));
        Assert.Collection(LoadingZone.Lines,
            line => Assert.Equal(GoldfishLineStatus.Read, line.Status),
            line =>
            {
                Assert.Equal("Warp {G}", line.Text);
                Assert.Equal(GoldfishLineStatus.Unread, line.Status);
            });

        var restricted = Card("Restricted", "Enchantment",
            LoadingZoneText.Replace("counters would", "+1/+1 counters would"), "{3}{G}", 4);
        Assert.Equal(1, Assert.Single(Profile(restricted).Library, card => card.Name == restricted.Name).CounterMultiplier);
    }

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

    [Fact]
    public void RemovalCanTargetLoadingZone()
    {
        var player = Player(LoadingZone);
        Add(player, LoadingZone with { Name = "Inert", CounterMultiplier = 1 });
        Assert.Null(player.RemovalTarget());
        var loadingZone = Add(player, LoadingZone);

        Assert.Same(loadingZone, player.RemovalTarget());
    }

    [Fact]
    public void NegativeCounterAmountIgnoresMultiplierAndTapBonus()
    {
        var player = Player(LoadingZone, Boimler);
        Add(player, LoadingZone);
        var boimler = Add(player, Boimler);
        player.Tap(boimler);

        Assert.Equal(-1, player.CounterAmount(boimler.Card, -1));
    }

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

    [Fact]
    public void DoublesChargeOnSpacecraftWithoutAStationProfile()
    {
        var ship = Ship() with { Station = null };
        var player = Player(ship, LoadingZone);
        Add(player, LoadingZone);

        player.Resolve(1, charge: 2);

        Assert.Equal(4, Assert.Single(player.Board, permanent => permanent.Card == ship).Charge);
    }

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

    [Fact]
    public void LoadingZoneDoesNotDoubleItsOwnEntryCounters()
    {
        var creatureZone = LoadingZone with { IsCreature = true, Types = CardType.Creature | CardType.Enchantment };
        var player = Player(creatureZone);

        player.Resolve(1, powerCounters: 2);

        Assert.Equal(2, Assert.Single(player.Board).PowerCounters);
    }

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

    private static GoldfishCard ProfileBoimler(string subject) => Assert.Single(Profile(
        Card(BoimlerName, "Legendary Creature — Human", BoimlerText.Replace("Whenever Brad Boimler", "Whenever " + subject),
            "{1}{W}", 2) with
        { Power = "2", Toughness = "2" }).Library, card => card.Name == BoimlerName);

    private static GoldfishCard ShipAtTier(int tier) => Ship() with { Station = new StationProfile([tier], tier) };
}
