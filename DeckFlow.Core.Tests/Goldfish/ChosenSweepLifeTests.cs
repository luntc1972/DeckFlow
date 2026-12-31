using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishShippedRuleTests;
using static DeckFlow.Core.Tests.Goldfish.TableChosenSweepTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks chosen sweep costs against life, mana, and cast triggers.</summary>
public sealed class ChosenSweepLifeTests
{
    private const string Deluge = "Toxic Deluge";
    private const string Dreams = "Sickening Dreams";
    private const string Lotho = "Lotho, Corrupt Shirriff";
    private const string Kambal = "Kambal, Consul of Allocation";
    private const string Krrik = "K'rrik, Son of Yawgmoth";

    /// <summary>Requires a sweep to survive cast triggers or leave the caster's resources unchanged.</summary>
    [Theory]
    [InlineData(Deluge, 5, Lotho, true)]
    [InlineData(Dreams, 4, Lotho, false)]
    [InlineData(Deluge, 6, Kambal, true)]
    [InlineData(Deluge, 5, Kambal, false)]
    [InlineData(Dreams, 5, Kambal, false)]
    public void CastNext_WithLifeLossOnCast_ResolvesAliveOrSpendsNothing(
        string name, int life, string listener, bool mustCast)
    {
        bool lotho = listener == Lotho;
        GoldfishCard[] opening = lotho
            ? [Sweep(name), Swamp, Ritual, LothoCard]
            : [Sweep(name), Swamp, Land, Land];

        RunTable(opening, lotho ? 1 : 3, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = life;
            if (lotho)
            {
                player.Resolve(4);
                player.Hand.Add(3);
            }
            else
            {
                ResolveKambal(game.Seats[0].Player);
            }

            player.Draw(name == Dreams ? 3 : 0);
            var first = AddCreature(game.Seats[0], Body(5, 1));
            var second = AddCreature(game.Seats[1], Body(5, 1));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            Assert.Null(caster.Loss);
            Assert.True(caster.Life > 0);
            if (player.Hand.Contains(1))
            {
                Assert.False(mustCast);
                assertUnspent();
                Assert.False(first.Removed);
                Assert.False(second.Removed);
            }
            else
            {
                Assert.True(first.Removed);
                Assert.True(second.Removed);
                Assert.Equal(lotho ? 2 : 1, player.SpellsCastThisTurn);
            }
        }, lotho ? null : ShippedCard(Kambal));
    }

    /// <summary>Checks that a free Deluge still leaves life for the rival's cast trigger.</summary>
    [Fact]
    public void Cast_WithFreeDelugeFacingKambal_ResolvesAliveOrSpendsNothing()
    {
        RunTable([Sweep(Deluge)], 0, (game, caster) =>
        {
            caster.Life = 5;
            ResolveKambal(game.Seats[0].Player);
            var victim = AddCreature(game.Seats[1], Body(5, 1));
            Action assertUnspent = CaptureResources(caster);

            caster.Player.Cast(1, free: true);

            Assert.Null(caster.Loss);
            Assert.True(caster.Life > 0);
            if (caster.Player.Hand.Contains(1))
            {
                assertUnspent();
                Assert.False(victim.Removed);
            }
            else
            {
                Assert.True(victim.Removed);
            }
        }, ShippedCard(Kambal));
    }

    /// <summary>Checks that X can preserve either the caster's life or a valuable friendly creature.</summary>
    [Theory]
    [InlineData(Dreams, 3, 3)]
    [InlineData(Deluge, 40, 0)]
    public void CastNext_WhenLargestSweepIsUnfavorable_UsesTwo(string name, int life, int otherCards)
    {
        RunSpell(Sweep(name), otherCards, (game, caster) =>
        {
            caster.Life = life;
            var own = name == Deluge ? AddCreature(caster, Body(6, 3)) : null;
            var first = AddCreature(game.Seats[0], Body(5, 2));
            var second = AddCreature(game.Seats[1], Body(5, 2));

            caster.Player.Policy.CastNext();

            Assert.DoesNotContain(1, caster.Player.Hand);
            Assert.Null(caster.Loss);
            Assert.Equal(life - 2, caster.Life);
            Assert.Equal(name == Dreams ? 3 : 1, caster.Player.Graveyard.Count);
            Assert.Equal(name == Dreams ? 1 : 0, caster.Player.Hand.Count);
            Assert.True(first.Removed);
            Assert.True(second.Removed);
            if (own is not null)
            {
                Assert.Contains(own, caster.Player.Board);
                Assert.False(own.Removed);
            }
        });
    }

    /// <summary>Requires the ritual and its intended sweep to succeed or leave all resources intact.</summary>
    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void CastNext_WithKrrikChangingPaymentAfterRitual_CastsBothOrSpendsNothing(int life)
    {
        RunTable([Sweep(Deluge), Land, Ritual, KrrikCard], 1, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = life;
            player.Resolve(4);
            player.Hand.Add(3);
            var own = AddCreature(caster, Body(6, 4));
            var victim = AddCreature(game.Seats[0], Body(5, 2));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            Assert.Null(caster.Loss);
            Assert.True(caster.Life > 0);
            Assert.False(own.Removed);
            if (player.Hand.Contains(1))
            {
                assertUnspent();
                Assert.False(victim.Removed);
            }
            else
            {
                Assert.DoesNotContain(3, player.Hand);
                Assert.Equal(2, player.SpellsCastThisTurn);
                Assert.True(victim.Removed);
            }
        });
    }

    /// <summary>Checks the ritual forecast against its pain and the cards left after casting the ritual.</summary>
    [Theory]
    [InlineData(Deluge, 3, 0, false)]
    [InlineData(Deluge, 4, 0, true)]
    [InlineData(Dreams, 4, 1, false)]
    [InlineData(Dreams, 4, 2, true)]
    public void CastNext_WithTalismanFundingRitual_AccountsForPainAndSpentCard(
        string name, int life, int otherCards, bool shouldCast)
    {
        RunTable([Sweep(name), Talisman, Ritual], 0, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = life;
            player.Resolve(2);
            player.Hand.Add(3);
            player.Draw(otherCards);
            var talisman = Assert.Single(player.Board);
            var victim = AddCreature(game.Seats[0], Body(5, 2));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            Assert.Null(caster.Loss);
            if (shouldCast)
            {
                Assert.Empty(player.Hand);
                Assert.Equal(name == Dreams ? 4 : 2, player.Graveyard.Count);
                Assert.True(talisman.Tapped);
                Assert.True(victim.Removed);
                Assert.Equal(life - 3, caster.Life);
            }
            else
            {
                assertUnspent();
                Assert.False(victim.Removed);
            }
        });
    }

    /// <summary>Checks that the exact cost reserves life for both K'rrik and colored-source pain before choosing X.</summary>
    [Fact]
    public void CastNext_WithKrrikLifeAndTalismanPain_ChoosesSurvivableAmount()
    {
        // The white pip forces Talisman pain and makes the two life payments change the chosen X.
        GoldfishCard deluge = Sweep(Deluge);
        deluge = deluge with
        {
            CastingCost = deluge.CastingCost with
            {
                Symbols = [.. deluge.CastingCost.Symbols, new(ManaColor.White)],
            },
        };
        GoldfishCard colorless = Land with
        {
            LandMana = new(ManaColor.Colorless, 1),
            LandTypes = ManaColor.Colorless,
        };
        RunTable([deluge, colorless, colorless, Talisman, KrrikCard], 2, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = 7;
            player.Resolve(4);
            player.Resolve(5);
            var victim = AddCreature(game.Seats[0], Body(8, 3));

            player.Policy.CastNext();

            Assert.DoesNotContain(1, player.Hand);
            Assert.True(victim.Removed);
            Assert.Null(caster.Loss);
            Assert.Equal(1, caster.Life);
            Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 4).Tapped);
        });
    }

    /// <summary>Uses the largest integer X that leaves positive fractional life.</summary>
    [Theory]
    [InlineData(4.5, 4)]
    [InlineData(1.5, 1)]
    public void CastNext_WithFractionalLife_LeavesCasterAlive(double life, int amount)
    {
        RunSpell(Sweep(Deluge), 0, (game, caster) =>
        {
            caster.Life = life;
            var victim = AddCreature(game.Seats[0], Body(5, amount));

            caster.Player.Policy.CastNext();

            Assert.DoesNotContain(1, caster.Player.Hand);
            Assert.True(victim.Removed);
            Assert.Equal(0.5, caster.Life);
            Assert.Null(caster.Loss);
        });
    }

    /// <summary>Preserves both Dreams discards when one would be needed to fund the spell.</summary>
    [Fact]
    public void CastNext_WithDiscardManaForDreams_LeavesHandAndManaUnchanged()
    {
        var skirge = Profile(Card("Skirge Familiar", "Creature", "Flying\nDiscard a card: Add {B}.",
            "{4}{B}", 5)).Library[0] with
        { Power = 3, Toughness = 2 };
        RunTable([Sweep(Dreams), Land, skirge], 1, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            player.Resolve(3);
            player.Draw(2);
            var first = AddCreature(game.Seats[0], Body(5, 2));
            var second = AddCreature(game.Seats[1], Body(5, 2));
            Cost cost = player.CostToPay(1, out int tax);
            Assert.True(player.Mana.CanPayAfterDiscardMana(cost, tax, excluded: 1));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            assertUnspent();
            Assert.Equal(0, player.DiscardManaActivations);
            Assert.False(first.Removed);
            Assert.False(second.Removed);
        });
    }

    /// <summary>Holds both spells when Kambal would drain the caster on the ritual and again on Deluge.</summary>
    [Fact]
    public void CastNext_WithKambalDrainingTheRitual_HoldsBothSpells()
    {
        RunTable([Sweep(Deluge), Swamp, Ritual], 1, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = 5;
            player.Hand.Add(3);
            ResolveKambal(game.Seats[0].Player);
            var victim = AddCreature(game.Seats[1], Body(5, 2));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            assertUnspent();
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.False(victim.Removed);
            Assert.Single(game.Seats[0].Player.Board);
            Assert.Null(caster.Loss);
        }, ShippedCard(Kambal));
    }

    /// <summary>Uses black mana for Dreams when the ritual puts life below K'rrik's payment threshold.</summary>
    [Fact]
    public void CastNext_WhenRitualChangesDreamsPayment_CastsBothSpells()
    {
        RunTable([Sweep(Dreams), Ritual, KrrikCard], 0, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = 7;
            player.Hand.Add(2);
            player.Resolve(3);
            player.Draw(3);
            var victim = AddCreature(game.Seats[0], Body(8, 3));

            player.Policy.CastNext();

            Assert.Empty(player.Hand);
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(1, player.Mana.Available);
            Assert.True(victim.Removed);
            Assert.Equal(2, caster.Life);
            Assert.Null(caster.Loss);
        });
    }

    /// <summary>Uses black mana for the second ritual when the first drops life below K'rrik's threshold.</summary>
    [Fact]
    public void CastNext_WhenFirstRitualChangesSecondRitualPayment_CastsAllThreeSpells()
    {
        // Require both rituals by raising Deluge's price to five mana.
        GoldfishCard deluge = Sweep(Deluge);
        deluge = deluge with { CastingCost = deluge.CastingCost with { Generic = 4 } };
        RunTable([deluge, Ritual, Ritual, KrrikCard], 0, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = 7;
            player.Hand.Add(2);
            player.Hand.Add(3);
            player.Resolve(4);
            var victim = AddCreature(game.Seats[0], Body(8, 4));

            player.Policy.CastNext();

            Assert.Empty(player.Hand);
            Assert.Equal(3, player.SpellsCastThisTurn);
            Assert.Equal(0, player.Mana.Available);
            Assert.True(victim.Removed);
            Assert.Equal(1, caster.Life);
            Assert.Null(caster.Loss);
        });
    }

    /// <summary>Holds both spells when the source paying for Deluge makes the required X lethal.</summary>
    [Fact]
    public void CastNext_WithTalismanPainWhenPayingForDeluge_HoldsBothSpells()
    {
        // Only the Talisman can pay the extra white pip.
        GoldfishCard deluge = Sweep(Deluge);
        deluge = deluge with
        {
            CastingCost = deluge.CastingCost with
            {
                Symbols = [.. deluge.CastingCost.Symbols, new(ManaColor.White)],
            },
        };
        RunTable([deluge, Swamp, Ritual, Talisman], 1, (game, caster) =>
        {
            GoldfishPlayer player = caster.Player;
            caster.Life = 3;
            player.Hand.Add(3);
            player.Resolve(4);
            var victim = AddCreature(game.Seats[0], Body(5, 2));
            Action assertUnspent = CaptureResources(caster);

            player.Policy.CastNext();

            assertUnspent();
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.False(victim.Removed);
            Assert.Null(caster.Loss);
        });
    }

    private static GoldfishCard Talisman => Profile(Card("Talisman of Hierarchy", "Artifact",
        "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", "{2}", 2)).Library[0];

    private static GoldfishCard KrrikCard => Profile(Card(Krrik, "Legendary Creature",
        "For each {B} in a cost, you may pay 2 life rather than pay that mana.\nWhenever you cast a black spell, put a +1/+1 counter on K'rrik.",
        "{4}{B/P}{B/P}{B/P}", 7)).Library[0] with
    { Power = 2, Toughness = 2 };

    internal static GoldfishCard Swamp => Land with
    {
        Name = "Swamp",
        LandMana = new(ManaColor.Black, 1),
        LandTypes = ManaColor.Black,
    };

    internal static GoldfishCard Ritual => Profile(Card("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1)).Library[0];

    internal static GoldfishCard LothoCard => Profile(Card(Lotho, "Legendary Creature",
        "Whenever a player casts their second spell each turn, you lose 1 life and create a Treasure token.",
        "{W}{B}", 2)).Library[0] with
    { Power = 2, Toughness = 1 };

    internal static void ResolveKambal(GoldfishPlayer rival)
    {
        Assert.True(rival.Hand.Remove(1));
        rival.Resolve(1);
        Assert.Contains(Assert.Single(rival.Board).Card.Effects,
            effect => effect.Trigger == Trigger.OpponentNoncreatureCast);
    }

    internal static Action CaptureResources(TableGame.Seat caster)
    {
        GoldfishPlayer player = caster.Player;
        var hand = player.Hand.ToArray();
        var graveyard = player.Graveyard.ToArray();
        var board = player.Board.Select(permanent => (permanent, permanent.Tapped)).ToArray();
        var life = caster.Life;
        var mana = player.Mana.Available;
        return () =>
        {
            Assert.Equal(hand, player.Hand.ToArray());
            Assert.Equal(graveyard, player.Graveyard.ToArray());
            Assert.Equal(board, player.Board.Select(permanent => (permanent, permanent.Tapped)).ToArray());
            Assert.Equal(life, caster.Life);
            Assert.Equal(mana, player.Mana.Available);
        };
    }
}
