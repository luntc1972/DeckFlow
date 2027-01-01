using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks table evaluation and resolution of variable sweeps under pressure.</summary>
public sealed class GoldfishVariableSweepPolicyTests
{
    private const string Deluge = "Toxic Deluge";
    private const string Dreams = "Sickening Dreams";

    /// <summary>Checks the X cap, the smaller available X, and the resources and victims charged once.</summary>
    [Theory]
    [InlineData(false, Deluge, 40, 4, 4)]
    [InlineData(true, Deluge, 40, 4, 4)]
    [InlineData(false, Deluge, 3, 4, 2)]
    [InlineData(true, Deluge, 3, 4, 2)]
    [InlineData(false, Dreams, 40, 4, 3)]
    [InlineData(true, Dreams, 40, 4, 3)]
    [InlineData(false, Dreams, 40, 2, 2)]
    [InlineData(true, Dreams, 40, 2, 2)]
    public void CastNext_WhenChosenSweepIsWorthwhile_PaysAndRemovesOnce(bool stack, string name, int life, int otherCards, int amount)
    {
        bool damage = name == Dreams;
        GoldfishCard victimCard = Body(5, amount);
        RunSpell(stack, Sweep(name), otherCards, (game, caster) =>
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
    [InlineData(false, Deluge, 40, 0, 5)]
    [InlineData(true, Deluge, 40, 0, 5)]
    [InlineData(false, Dreams, 40, 0, 4)]
    [InlineData(true, Dreams, 40, 0, 4)]
    [InlineData(false, Deluge, 40, 3, 2)]
    [InlineData(true, Deluge, 40, 3, 2)]
    [InlineData(false, Dreams, 40, 3, 2)]
    [InlineData(true, Dreams, 40, 3, 2)]
    public void CastNext_WhenChosenSweepIsUnsafe_KeepsSpell(bool stack, string name, int life, int ownPower, int victimToughness)
    {
        RunSpell(stack, Sweep(name), 3, (game, caster) =>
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
    [InlineData(false, 5, 2)]
    [InlineData(true, 5, 2)]
    [InlineData(false, 4, 2)]
    [InlineData(true, 4, 2)]
    [InlineData(false, 3, 1)]
    [InlineData(true, 3, 1)]
    [InlineData(false, 2, 1)]
    [InlineData(true, 2, 1)]
    public void CastNext_WithTalismanAsOnlyBlackSource_CastsDelugeOrSpendsNothing(bool stack, int life, int toughness)
    {
        var talisman = Profile(Card("Talisman of Hierarchy", "Artifact",
            "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", "{2}", 2)).Library[0];
        RunSpell(stack, Sweep(Deluge), 0, (game, caster) =>
        {
            caster.Life = life;
            var first = AddCreature(game.Seats[0], Body(4, toughness));
            var second = AddCreature(game.Seats[1], Body(4, toughness));
            var untapped = caster.Player.Board.Where(permanent => !permanent.Tapped).ToArray();

            caster.Player.Policy.CastNext();

            if (life >= 3)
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_SmallerAmountSparesFriendlyCreature_UsesSameXOnResolution(bool stack)
    {
        RunSpell(stack, Sweep(Deluge), 0, (game, caster) =>
        {
            var survivor = AddCreature(caster, Body(10, 3));
            var victim = AddCreature(game.Seats[0], Body(4, 2));
            double life = caster.Life;

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.Equal(life - 2, caster.Life);
            Assert.True(victim.Removed);
            Assert.False(survivor.Removed);
            Assert.Equal(-2, survivor.TemporaryToughness);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_DamageWouldKillCaster_SpendsNothing(bool stack)
    {
        RunSpell(stack, Sweep(Dreams), 3, (game, caster) =>
        {
            caster.Life = 3;
            var victim = AddCreature(game.Seats[0], Body(4, 3));

            Assert.Equal(GoldfishCastResult.None, caster.Player.Policy.CastNext());

            Assert.False(victim.Removed);
            Assert.Equal(3, caster.Life);
            Assert.Equal(4, caster.Player.Hand.Count);
            Assert.All(caster.Player.Board, source => Assert.False(source.Tapped));
        });
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    public void CastNext_RitualUsesCardRequiredToDiscard_RequiresOtherCard(bool stack, int extras)
    {
        var ritual = Profile(Card("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1)).Library[0];
        var swamp = Land with { LandMana = new Mana(ManaColor.Black, 1) };
        RunTable(stack, [Sweep(Dreams), swamp, ritual], 1, (game, caster) =>
        {
            var player = caster.Player;
            var victim = AddCreature(game.Seats[0], Body(5, 1));
            player.Hand.Add(3);
            player.Draw(extras);
            double life = caster.Life;

            var result = player.Policy.CastNext();

            Assert.Equal(extras == 0 ? GoldfishCastResult.None : GoldfishCastResult.Progress, result);
            Assert.Equal(extras == 1, victim.Removed);
            Assert.Equal(life - extras, caster.Life);
            Assert.Equal(extras == 1, Assert.Single(player.Board).Tapped);
            Assert.Equal(extras == 0 ? 2 : 0, player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    public void CastNext_DiscardOutletReservesCardsForSweep_DoesNotSpendLastCardForMana(bool stack, int extras)
    {
        var outlet = Profile(Card("Skirge Familiar", "Creature", "Flying\nDiscard a card: Add {B}.", "{4}{B}", 5))
            .Library[0] with
        { Power = 3, Toughness = 2 };
        var swamp = Land with { LandMana = new Mana(ManaColor.Black, 1) };
        RunTable(stack, [Sweep(Dreams), swamp, outlet], 1, (game, caster) =>
        {
            var player = caster.Player;
            player.Resolve(3);
            player.Draw(extras);
            var victim = AddCreature(game.Seats[0], Body(8, 1));
            double life = caster.Life;

            var result = player.Policy.CastNext();

            if (extras == 1)
            {
                Assert.Equal(GoldfishCastResult.None, result);
                Assert.Equal(2, player.Hand.Count);
                Assert.False(victim.Removed);
                Assert.All(player.Board, source => Assert.False(source.Tapped));
                return;
            }

            Assert.Equal(GoldfishCastResult.Progress, result);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Empty(player.Hand);
            Assert.True(victim.Removed);
            Assert.Equal(life - 1, caster.Life);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_DamageWithOneLifeToSpare_ChoosesSurvivableX(bool stack)
    {
        RunSpell(stack, Sweep(Dreams), 3, (game, caster) =>
        {
            caster.Life = 3;
            var victim = AddCreature(game.Seats[0], Body(4, 2));

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());

            Assert.Equal(1, caster.Life);
            Assert.True(victim.Removed);
            Assert.Single(caster.Player.Hand);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_DamageFinishesWoundedCreature_IncludesMarkedDamage(bool stack)
    {
        RunSpell(stack, Sweep(Dreams), 1, (game, caster) =>
        {
            var victim = AddCreature(game.Seats[0], Body(5, 2));
            if (game.StackPilot is { } pilot)
            {
                pilot.MarkDamage(victim, 1);
            }
            else
            {
                victim.LegacyDamage = 1;
            }

            Assert.Equal(GoldfishCastResult.Progress, caster.Player.Policy.CastNext());
            Assert.True(victim.Removed);
        });
    }

    [Fact]
    public void CastNext_FullSweepAgainstPressure_LeavesLargeFriendlyCreatureAlive()
    {
        var game = AbstractGame(Sweep(Deluge), PodProfile.ForBracket(3));
        game.Rivals[0].Pressure = 100;
        var player = game.Player!;
        var survivor = new GoldfishPlayer.Permanent(Body(5, 5), -1, 0, false, false, 5);
        player.Board.Add(survivor);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.Equal(0, game.Rivals[0].Pressure);
        Assert.False(survivor.Removed);
        Assert.Equal(-4, survivor.TemporaryToughness);
    }

    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(false, false, 3)]
    [InlineData(false, true, 2)]
    [InlineData(false, true, 3)]
    [InlineData(true, false, 2)]
    [InlineData(true, false, 3)]
    [InlineData(true, true, 2)]
    [InlineData(true, true, 3)]
    public void FreeCast_UsesSurvivableXOrPutsUncastSpellInHand(bool stack, bool discover, int toughness)
    {
        var lands = ManaLands.Select((land, i) => land with { Name = $"Land {i}" }).ToArray();
        RunTable(stack, [Blank, .. lands, Sweep(Dreams)], 3, (game, caster) =>
        {
            var player = caster.Player;
            player.Hand.AddRange([5, 6, 7]);
            caster.Life = 3;
            var victim = AddCreature(game.Seats[0], Body(8, toughness));
            int[] before = player.Hand.ToArray();
            if (discover)
            {
                player.Discover(2);
            }
            else
            {
                player.RevealTop();
            }

            if (toughness == 3)
            {
                Assert.Equal(3, caster.Life);
                Assert.False(victim.Removed);
                Assert.Equal(before.Append(8), player.Hand);
                return;
            }
            Assert.Equal(1, caster.Life);
            Assert.True(victim.Removed);
            Assert.Equal(2, player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayLeftovers_RejectedDamageSweep_LeavesHandAndLifeAlone(bool stack)
    {
        RunSpell(stack, Sweep(Dreams), 3, (game, caster) =>
        {
            caster.Life = 3;
            AddCreature(game.Seats[0], Body(8, 5));
            var hand = caster.Player.Hand.ToArray();
            GoldfishLeftovers.Play(caster.Player);
            Assert.Equal(hand, caster.Player.Hand);
            Assert.Equal(3, caster.Life);
        });
    }

    [Fact]
    public void PlayLeftovers_AbstractLethalSweep_LeavesHandAndLifeAlone()
    {
        var game = AbstractGame(Sweep(Dreams), PodProfile.ForBracket(3));
        game.Rivals[0].Pressure = 100;
        game.Life = 3;
        var player = game.Player!;
        player.Draw(3);
        var hand = player.Hand.ToArray();
        GoldfishLeftovers.Play(player);
        Assert.Equal(hand, player.Hand);
        Assert.Equal(3, game.Life);
    }

    /// <summary>Runs one cast decision in the scripted caster's first main phase.</summary>
    private static void RunSpell(bool stack, GoldfishCard spell, int otherCards, Action<TableGame, TableGame.Seat> verify,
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
        RunTable(stack, opening, manaArtifact is null ? 6 : 5, (game, seat) =>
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
    private static void RunTable(bool stack, GoldfishCard[] opening, int landCount,
        Action<TableGame, TableGame.Seat> verify, GoldfishCard? rivalCard = null)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], opening);
        if (rivalCard is not null)
        {
            decks[0] = Deck([Blank], [rivalCard]);
        }

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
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
    private static void PrepareMana(GoldfishPlayer player, int landCount = 6)
    {
        player.Hand.Clear();
        player.Hand.Add(1);
        for (int id = 2; id <= landCount + 1; id++)
        {
            player.EnterLand(id);
        }
    }

    /// <summary>Builds the same spell and mana fixture for an abstract game.</summary>
    private static GoldfishGame AbstractGame(GoldfishCard spell, PodProfile? profile, int seed = 7)
    {
        var game = new GoldfishGame(Deck([Blank], [spell, .. ManaLands]), profile, seed, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Player!.Open();
        PrepareMana(game.Player!);
        return game;
    }

    private static GoldfishCard Body(int power, int toughness) =>
        Creature("Creature", power) with { Toughness = toughness };

    /// <summary>Profiles the printed sweeper.</summary>
    private static GoldfishCard Sweep(string name) => name switch
    {
        Deluge => Profile(Card(Deluge, "Sorcery",
            "As an additional cost to cast this spell, pay X life.\nAll creatures get -X/-X until end of turn.",
            "{2}{B}", 3)).Library[0],
        _ => Profile(Card(Dreams, "Sorcery",
            "As an additional cost to cast this spell, discard X cards.\nSickening Dreams deals X damage to each creature and each player.",
            "{1}{B}", 2)).Library[0],
    };
}
