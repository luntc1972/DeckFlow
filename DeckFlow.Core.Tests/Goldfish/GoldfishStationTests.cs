using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStationTests
{
    [Fact]
    public void ProfilesPrintedTiersAndChargeEffects()
    {
        var cards = Profile(
            Card("U.S.S. Defiant, Tough Little Ship", "Legendary Artifact — Spacecraft",
                "When U.S.S. Defiant enters, destroy up to one target artifact or enchantment.\n"
                + "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 5+.)\n"
                + "5+ | Flying, hexproof") with
            { Power = "6" },
            Card("S.S. Botany Bay", "Legendary Artifact — Spacecraft", "Station\n8+ | Flying") with { Power = "5" },
            Card("Deep Space 9", "Legendary Artifact — Spacecraft",
                "When Deep Space 9 enters and at the beginning of your upkeep, exile the top four cards of your library. Put all permanent cards exiled this way onto the battlefield.\n"
                + "Station\n9+ | Creatures you control get +3/+3."),
            Card("Starship Enterprise", "Legendary Artifact — Spacecraft",
                "Landfall — Whenever a land you control enters, put four charge counters on Starship Enterprise.\n"
                + "Station\n16+ | Flying\nWhenever Starship Enterprise deals combat damage to a player, draw that many cards.")
                with
            { Power = "6" }).Library;

        var defiant = Assert.Single(cards, card => card.Name.StartsWith("U.S.S. Defiant", StringComparison.Ordinal));
        var bay = Assert.Single(cards, card => card.Name == "S.S. Botany Bay");
        var station = Assert.Single(cards, card => card.Name == "Deep Space 9");
        var enterprise = Assert.Single(cards, card => card.Name == "Starship Enterprise");
        Assert.Equal(5, defiant.Station!.CreatureTier);
        Assert.Equal(8, bay.Station!.CreatureTier);
        Assert.True(bay.IsEvasive);
        Assert.Null(station.Station!.CreatureTier);
        Assert.Equal(2, station.Effects.Count);
        var exile = Assert.Single(station.Effects, effect => effect.Kind == EffectKind.ExilePermanents);
        Assert.Equal(Trigger.EntersAndUpkeep, exile.Trigger);
        Assert.Equal(4, exile.Amount);
        Assert.Single(station.Effects, effect => effect.MinimumCharge == 9);
        Assert.Equal(16, enterprise.Station!.CreatureTier);
        Assert.Contains(enterprise.Effects, effect => effect.Kind == EffectKind.Charge
            && effect.Trigger == Trigger.Landfall && effect.Amount == 4);
        Assert.Contains(enterprise.Effects, effect => effect.Kind == EffectKind.Draw
            && effect.Trigger == Trigger.CombatDamage && effect.MinimumCharge == 16 && effect.AmountFromDamage);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 6)]
    public void NewCrewStationsAndOnlyReadyShipAttacks(bool haste, int damage)
    {
        var player = Player();
        var ship = Add(player, Ship() with { HasHaste = haste });
        var crew = Add(player, Creature(5));

        GoldfishStation.Play(player, beforeCombat: true);
        GoldfishCombat.Attack(player);

        Assert.True(crew.Tapped);
        Assert.True(ship.Creature);
        Assert.Equal((double)damage, ((GoldfishGame)player.Driver).Rivals.Sum(rival => 40 - rival.Life));
        if (!haste)
        {
            var readyShip = Add(player, Ship(), entered: -1);
            readyShip.Charge = 5;
            GoldfishCombat.Attack(player);
            Assert.True(readyShip.Tapped);
        }
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 3)]
    public void NewlyChargedShipWinsOneTurnEarlierWithHaste(bool haste, int turn)
    {
        GoldfishDeck deck = Deck([Ship() with { Power = 40, HasHaste = haste }], [Creature(5)]);
        var game = new GoldfishGame(deck, null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });

        game.Play();

        Assert.Equal(GoldfishStatistics.Outcome.Combat, game.Result);
        Assert.Equal(turn, game.Turn);
    }

    [Fact]
    public void StationSkipsTappedZeroPowerAndItselfAndStopsAtUsefulTier()
    {
        var player = Player();
        var ship = Add(player, Ship());
        var zero = Add(player, Creature(0));
        var tapped = Add(player, Creature(9));
        tapped.Tapped = true;
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(0, ship.Charge);
        Assert.False(zero.Tapped);

        var crew = Add(player, Creature(5));
        var extra = Add(player, Creature(6));
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(5, ship.Charge);
        Assert.True(crew.Tapped);
        Assert.False(extra.Tapped);

        var other = Add(player, Ship());
        extra.Tapped = true;
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.True(ship.Tapped);
        Assert.Equal(6, other.Charge);
    }

    [Fact]
    public void SweepLeavesUnchargedShipAndRecastResetsCounters()
    {
        var player = Player(Ship(), Ship());
        player.Resolve(1);
        player.Resolve(2);
        var charged = player.Board[0];
        charged.Charge = 5;
        player.SweepCreatures();
        Assert.Equal(2, Assert.Single(player.Board).Id);
        player.Resolve(charged.Id);
        Assert.Equal(0, Assert.Single(player.Board, permanent => permanent.Id == charged.Id).Charge);
    }

    [Fact]
    public void PumpTurnsOnAtNine()
    {
        var player = Player();
        var station = Add(player, Ship() with
        {
            Station = new StationProfile([9], null),
            Effects = [new Effect(EffectKind.TeamPump, Trigger.Continuous, 3) { MinimumCharge = 9 }],
        });
        var creature = Add(player, Creature(2));
        station.Charge = 8;
        Assert.Equal(2, GoldfishEffects.Power(player, creature));
        station.Charge++;
        Assert.Equal(5, GoldfishEffects.Power(player, creature));
        Assert.False(station.Creature);
    }

    [Fact]
    public void EntryChargeMultiplierAndSpacecraftAnthemStack()
    {
        var player = Player(Ship());
        var profiles = Profile(
            Card("Zefram Cochrane, Warp Pioneer", "Legendary Creature — Human Pilot",
                "Spacecraft you control enter with two additional charge counters on them."),
            Card("Sulu", "Legendary Creature — Human Pilot",
                "Sulu stations Spacecraft as though his power were tripled.") with
            { Power = "1" }).Library;
        Add(player, Assert.Single(profiles, card => card.Name == "Zefram Cochrane, Warp Pioneer"));
        var sulu = Add(player, Assert.Single(profiles, card => card.Name == "Sulu"));
        Assert.Equal(3, sulu.Card.StationMultiplier);
        Add(player, Creature(0) with
        {
            Effects = [new Effect(EffectKind.TeamPump, Trigger.Continuous, 3) { SpacecraftOnly = true }],
        });
        player.Resolve(1);
        var ship = player.Board[^1];
        Assert.Equal(2, ship.Charge);
        GoldfishStation.Play(player, beforeCombat: true);
        Assert.Equal(5, ship.Charge);
        Assert.Equal(9, GoldfishEffects.Power(player, ship));
        Assert.Equal(1, GoldfishEffects.Power(player, sulu));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 3)]
    public void OnlyVigilantAttackerCanStationAfterCombat(bool vigilance, int charge)
    {
        var player = Player();
        var ship = Add(player, Ship());
        Add(player, Creature(3) with { HasVigilance = vigilance }, entered: -1);
        GoldfishCombat.Attack(player);
        GoldfishStation.Play(player, beforeCombat: false);
        Assert.Equal(charge, ship.Charge);
    }

    [Fact]
    public void FederationResupplyFindsSpacecraft()
    {
        var resupply = Assert.Single(Profile(Card("Federation Resupply", "Sorcery",
            "Search your library for an Aura, Equipment, or Spacecraft card, reveal it, put it into your hand, then shuffle.")).Library,
            card => card.Name == "Federation Resupply");
        Assert.True(resupply.Search!.Types.HasFlag(CardType.Spacecraft));
        var player = Player(Blank, Blank, Blank, Blank, Blank, Blank, Blank, Ship());
        player.Open();
        player.Hand.Clear();
        player.Policy.Search.Resolve(resupply);
        Assert.Equal(8, Assert.Single(player.Hand));
    }

    /// <summary>Checks that a board bonus unlocks a charge-gated entry effect.</summary>
    [Fact]
    public void ChargeGatedEntryEffectUsesBonusFromOtherPermanents()
    {
        var ship = Ship();
        var player = Player(ship);
        var effect = new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)
        {
            Approximation = new(1, null, 0, 1, null, null),
            MinimumCharge = 2,
        };

        int? entryCharge = null;
        Assert.False(player.FiresOnEntry(ship, effect, ref entryCharge, isCommander: false));

        Add(player, Creature(1) with { SpacecraftEntryCharge = 2 });
        entryCharge = null;
        Assert.True(player.FiresOnEntry(ship, effect, ref entryCharge, isCommander: false));
        Assert.Equal(2, entryCharge);
    }

    internal static GoldfishCard Ship() => Spell("Ship", 0) with
    {
        Power = 6,
        Types = CardType.Artifact | CardType.Spacecraft,
        IsPermanent = true,
        Station = new StationProfile([5], 5),
    };

    private static GoldfishCard Creature(int power) => Spell("Crew", 0) with
    {
        Power = power,
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
    };

    internal static GoldfishPlayer Player(params GoldfishCard[] library) =>
        new GoldfishGame(Deck([Blank], library), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }).Player!;

    internal static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int entered = 0)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -1, entered, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
