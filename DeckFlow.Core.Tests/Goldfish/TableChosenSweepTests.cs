using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks table evaluation and resolution of chosen-X and modal sweepers.</summary>
public sealed class TableChosenSweepTests
{
    private const string Deluge = "Toxic Deluge";
    private const string Dreams = "Sickening Dreams";
    private const string Crux = "Crux of Fate";
    private const string Damnation = "Damnation";

    /// <summary>Checks the X cap, the smaller available X, and the resources and victims charged once.</summary>
    [Theory]
    [InlineData(Deluge, 40, 4, 4)]
    [InlineData(Deluge, 3, 4, 2)]
    [InlineData(Dreams, 40, 4, 3)]
    [InlineData(Dreams, 40, 2, 2)]
    public void CastNext_WhenChosenSweepIsWorthwhile_PaysAndRemovesOnce(string name, int life, int otherCards, int amount)
    {
        bool damage = name == Dreams;
        GoldfishCard victimCard = Body(5, amount);
        RunSpell(Sweep(name), otherCards, (game, caster) =>
        {
            caster.Life = life;
            var rival = game.Seats[0];
            double rivalLife = rival.Life;
            var own = AddCreature(caster, Body(2, amount));
            var ownSurvivor = AddCreature(caster, Body(10, amount + 1));
            var invulnerable = AddCreature(rival, Body(1, amount));
            invulnerable.TemporaryIndestructible = true;
            var victim = new GoldfishPlayer.Permanent(victimCard, 1, -1, false, false, victimCard.Power);
            rival.Player.Hand.Remove(1);
            rival.Player.Board.Add(victim);

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.Equal(life - amount, caster.Life);
            Assert.Equal(rivalLife - (damage ? amount : 0), rival.Life);
            Assert.Equal(otherCards - (damage ? amount : 0), caster.Player.Hand.Count);
            Assert.Equal(damage ? amount + 1 : 1, caster.Player.Graveyard.Count);
            Assert.True(own.Removed);
            Assert.False(ownSurvivor.Removed);
            Assert.True(victim.Removed);
            Assert.DoesNotContain(victim, rival.Player.Board);
            Assert.Equal(!damage, invulnerable.Removed);
        }, victimCard);
    }

    /// <summary>Checks that no victim, an unfavorable trade, or lethal self-damage prevents casting.</summary>
    [Theory]
    [InlineData(Deluge, 40, 0, 5)]
    [InlineData(Dreams, 40, 0, 4)]
    [InlineData(Deluge, 40, 3, 2)]
    [InlineData(Dreams, 40, 3, 2)]
    public void CastNext_WhenChosenSweepIsUnsafe_KeepsSpell(string name, int life, int ownPower, int victimToughness)
    {
        RunSpell(Sweep(name), 3, (game, caster) =>
        {
            caster.Life = life;
            if (ownPower > 0)
            {
                AddCreature(caster, Body(ownPower, 2));
            }

            var rival = game.Seats[0];
            var candidate = AddCreature(rival, Body(5, victimToughness));
            var large = AddCreature(rival, Body(20, 6));

            Assert.Equal(GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.Contains(1, caster.Player.Hand);
            Assert.Equal(4, caster.Player.Hand.Count);
            Assert.Empty(caster.Player.Graveyard);
            Assert.Equal(life, caster.Life);
            Assert.False(candidate.Removed);
            Assert.False(large.Removed);
        });
    }

    /// <summary>Checks that paying for Deluge with a pain source either completes the sweep or spends nothing.</summary>
    [Theory]
    [InlineData(5, 2)]
    [InlineData(4, 2)]
    [InlineData(3, 1)]
    [InlineData(2, 1)]
    public void CastNext_WithTalismanAsOnlyBlackSource_CastsDelugeOrSpendsNothing(int life, int toughness)
    {
        var talisman = Profile(Card("Talisman of Hierarchy", "Artifact",
            "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", "{2}", 2)).Library[0];
        RunSpell(Sweep(Deluge), 0, (game, caster) =>
        {
            caster.Life = life;
            var first = AddCreature(game.Seats[0], Body(4, toughness));
            var second = AddCreature(game.Seats[1], Body(4, toughness));
            var untapped = caster.Player.Board.Where(permanent => !permanent.Tapped).ToArray();

            caster.Player.Policy.CastNext();

            if (life >= 4)
            {
                Assert.DoesNotContain(1, caster.Player.Hand);
            }

            if (caster.Player.Hand.Contains(1))
            {
                Assert.Equal(life, caster.Life);
                Assert.All(untapped, permanent => Assert.False(permanent.Tapped));
                Assert.False(first.Removed);
                Assert.False(second.Removed);
                return;
            }

            Assert.True(life > 2);
            Assert.True(first.Removed);
            Assert.True(second.Removed);
            Assert.True(Assert.Single(untapped, permanent => permanent.Card.Name == talisman.Name).Tapped);
            int minimumX = toughness;
            int maximumX = Math.Min(4, life - 2);
            Assert.InRange(caster.Life, life - 1d - maximumX, life - 1d - minimumX);
        }, manaArtifact: talisman);
    }

    /// <summary>Checks that Crux of Fate treats changeling as a Dragon in both modes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_WithChangelingAndOneWorthwhileCruxMode_SweepsOnlyThatGroup(bool dragons)
    {
        RunSpell(Sweep(Crux), 0, (game, caster) =>
        {
            var rival = game.Seats[0];
            var victim = AddCreature(rival, Body(6, 4, dragons));
            var survivor = AddCreature(rival, Body(3, 4, !dragons));
            var own = AddCreature(caster, Body(4, 4, !dragons));
            var changeling = AddCreature(rival, Body(1, 4) with { OracleText = "Changeling" });

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.True(victim.Removed);
            Assert.False(survivor.Removed);
            Assert.False(own.Removed);
            Assert.Equal(dragons, changeling.Removed);
            Assert.Equal(1, caster.SweepersCast);
        });
    }

    /// <summary>Guards Damnation at the exact rival-to-caster power threshold.</summary>
    [Fact]
    public void CastNext_WithDamnationAtSweepThreshold_DestroysBothSides()
    {
        RunSpell(Sweep(Damnation), 0, (game, caster) =>
        {
            var own = AddCreature(caster, Body(3, 3));
            var enemy = AddCreature(game.Seats[0], Body(6, 6));

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.True(own.Removed);
            Assert.True(enemy.Removed);
            Assert.Equal(1, caster.SweepersCast);
        });
    }

    /// <summary>Checks that bracket pressure makes Crux castable in the same situation as Damnation.</summary>
    [Theory]
    [InlineData(Crux)]
    [InlineData(Damnation)]
    public void CastNext_WithBracketSweepPressure_CastsSweeper(string name)
    {
        GoldfishGame game = AbstractGame(Sweep(name), PodProfile.ForBracket(3));
        game.Rivals[0].Pressure = 100;
        GoldfishPlayer player = game.Player!;
        Assert.True(game.CanSweep);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.DoesNotContain(1, player.Hand);
        Assert.True(game.Rivals[0].Pressure < 100);
    }

    /// <summary>Requires full X and the same pressure and creature conditions as a fixed sweep.</summary>
    [Theory]
    [InlineData(Deluge, true, 0, 5, 0, 4)]
    [InlineData(Dreams, true, 0, 4, 3, 3)]
    [InlineData(Deluge, false, 0, 5, 0, 0)]
    [InlineData(Dreams, false, 0, 4, 3, 0)]
    [InlineData(Deluge, true, 2, 5, 0, 0)]
    [InlineData(Dreams, true, 2, 4, 3, 0)]
    [InlineData(Deluge, true, 0, 4, 0, 0)]
    [InlineData(Dreams, true, 0, 4, 2, 0)]
    [InlineData(Dreams, true, 0, 3, 3, 0)]
    public void CastNext_WithBracketChosenSweep_RequiresFullAmountAndClearsPressure(
        string name, bool pressured, int creatures, int life, int otherCards, int expectedAmount)
    {
        GoldfishGame game = AbstractGame(Sweep(name), PodProfile.ForBracket(3));
        GoldfishPlayer player = game.Player!;
        var rival = game.Rivals[0];
        game.Life = life;
        if (pressured)
        {
            rival.Pressure = 100;
            Assert.True(rival.Pressure > rival.Profile!.PressureGrace);
        }
        Assert.Equal(pressured, game.CanSweep);

        player.Draw(otherCards);
        for (int count = 0; count < creatures; count++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Body(2, 2), -1, 0, false, false, 2));
        }

        int[] hand = player.Hand.ToArray();
        int mana = player.Mana.Available;
        int pressure = rival.Pressure;

        player.Policy.CastNext();

        if (expectedAmount == 0)
        {
            Assert.Equal(pressure, rival.Pressure);
            Assert.Equal(hand, player.Hand.ToArray());
            Assert.Equal(life, game.Life);
            Assert.Equal(creatures, player.CreatureCount);
            Assert.Empty(player.Graveyard);
            Assert.All(player.Board, permanent => Assert.False(permanent.Tapped));
            Assert.Equal(mana, player.Mana.Available);
            return;
        }

        int discards = name == Dreams ? expectedAmount : 0;
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(otherCards - discards, player.Hand.Count);
        Assert.Equal(1 + discards, player.Graveyard.Count);
        Assert.Equal(life - expectedAmount, game.Life);
        Assert.Equal(0, rival.Pressure);
        Assert.True(player.Mana.Available < mana);
    }

    /// <summary>Runs one cast decision in the scripted caster's first main phase.</summary>
    internal static void RunSpell(GoldfishCard spell, int otherCards, Action<TableGame, TableGame.Seat> verify,
        GoldfishCard? rivalCard = null, GoldfishCard? manaArtifact = null)
    {
        GoldfishCard colorless = Land with
        {
            LandMana = new Mana(ManaColor.Colorless, 1),
            LandTypes = ManaColor.Colorless,
        };
        GoldfishCard[] opening = manaArtifact is null
            ? [spell, .. ManaLands]
            : [spell, .. Enumerable.Repeat(colorless, 5), manaArtifact];
        RunTable(opening, manaArtifact is null ? 6 : 5, (game, seat) =>
        {
            if (manaArtifact is not null)
            {
                seat.Player.Resolve(7);
            }

            seat.Player.Draw(otherCards);
            verify(game, seat);
        }, rivalCard);
    }

    /// <summary>Prepares the scripted caster's opening hand and lands before the first cast decision.</summary>
    internal static void RunTable(GoldfishCard[] opening, int landCount,
        Action<TableGame, TableGame.Seat> verify, GoldfishCard? rivalCard = null)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], opening);
        if (rivalCard is not null)
        {
            decks[0] = Deck([Blank], [rivalCard]);
        }

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var caster = game.Seats[2];
        bool verified = false;
        game.Run(default, seat =>
        {
            if (seat != caster || game.Turn != 1 || verified)
            {
                return;
            }

            verified = true;
            PrepareMana(seat.Player, landCount);
            verify(game, seat);
        });
        Assert.True(verified);
    }

    [Theory]
    [InlineData(Deluge)]
    [InlineData(Dreams)]
    [InlineData(Crux)]
    public void Run_ChosenSweep_OmitsCardFromUnreadList(string name)
    {
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [Sweep(name), Land]);

        var seat = TableSimulator.Run(decks, new TableOptions { Games = 100, Seed = 7 }).Seats[0];

        Assert.DoesNotContain(name, seat.UnmodelledCards);
    }

    [Theory]
    [InlineData(Deluge)]
    [InlineData(Dreams)]
    [InlineData(Crux)]
    public void FromDeck_ChosenSweep_ReportsSupportedInteraction(string name)
    {
        var explanation = TableDeckExplanation.FromDeck(Deck([Blank], [Sweep(name)]));

        Assert.True(Assert.Single(explanation.InteractionCards, card => card.Name == name).Supported);
    }

    [Fact]
    public void Run_UnsupportedTargeting_ReportsUnreadAndUnsupportedInteraction()
    {
        var spell = Profile(Card("Fixture removal", "Instant", "Destroy target tapped creature.", "{1}{B}", 2)).Library[0];
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [spell, Land]);

        var seat = TableSimulator.Run(decks, new TableOptions { Games = 100, Seed = 7 }).Seats[0];

        Assert.Contains(spell.Name, seat.UnmodelledCards);
        Assert.False(Assert.Single(seat.Explanation!.InteractionCards, card => card.Name == spell.Name).Supported);
    }

    /// <summary>Provides white, blue, red and black sources for the test spells.</summary>
    private static GoldfishCard[] ManaLands =>
    [
        Land, Land with { LandMana = new Mana(ManaColor.Blue, 1) },
        Land with { LandMana = new Mana(ManaColor.Red, 1) },
        Land with { LandMana = new Mana(ManaColor.Black, 1) },
        Land with { LandMana = new Mana(ManaColor.Blue, 1) },
        Land with { LandMana = new Mana(ManaColor.Black, 1) },
    ];

    /// <summary>Leaves only the test spell in hand and puts the fixture lands in play.</summary>
    internal static void PrepareMana(GoldfishPlayer player, int landCount = 6)
    {
        player.Hand.Clear();
        player.Hand.Add(1);
        for (int id = 2; id <= landCount + 1; id++)
        {
            player.EnterLand(id);
        }
    }

    /// <summary>Builds the same spell and mana fixture for an abstract game.</summary>
    internal static GoldfishGame AbstractGame(GoldfishCard spell, PodProfile? profile, int seed = 7)
    {
        var game = new GoldfishGame(Deck([Blank], [spell, .. ManaLands]), profile, seed, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Player!.Open();
        PrepareMana(game.Player!);
        return game;
    }

    /// <summary>Creates a creature with controlled power, toughness and Dragon subtype.</summary>
    internal static GoldfishCard Body(int power, int toughness, bool dragon = false) =>
        Creature("Creature", power) with
        {
            Toughness = toughness,
            CreatureSubtypes = dragon ? ["Dragon"] : [],
        };

    /// <summary>Profiles the printed sweeper.</summary>
    internal static GoldfishCard Sweep(string name) => name switch
    {
        Deluge => Profile(Card(Deluge, "Sorcery",
            "As an additional cost to cast this spell, pay X life.\nAll creatures get -X/-X until end of turn.",
            "{2}{B}", 3)).Library[0],
        Dreams => Profile(Card(Dreams, "Sorcery",
            "As an additional cost to cast this spell, discard X cards.\nSickening Dreams deals X damage to each creature and each player.",
            "{1}{B}", 2)).Library[0],
        Crux => Profile(Card(Crux, "Sorcery",
            "Choose one —\n• Destroy all Dragon creatures.\n• Destroy all non-Dragon creatures.",
            "{3}{U}{U}", 5)).Library[0],
        _ => Profile(Card(Damnation, "Sorcery",
            "Destroy all creatures. They can't be regenerated.", "{2}{B}{B}", 4)).Library[0],
    };
}
