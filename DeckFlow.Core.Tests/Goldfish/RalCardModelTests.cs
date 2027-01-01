using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises Ral engines through the pilot's ordinary cast, draw and main phase paths.</summary>
public sealed class RalCardModelTests
{
    private static readonly GoldfishCard Instant = Spell("Test instant", 0) with { Types = CardType.Instant };

    /// <summary>The copy triggers magecraft but does not add to the cast count.</summary>
    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(true, false, 6)]
    [InlineData(false, true, 6)]
    [InlineData(true, true, 9)]
    public void Cast_GalvanicIterationAndMagecraft_TriggersCopiesWithoutExtraCasts(bool veyran, bool prodigy, int triggers)
    {
        var batchListener = Creature("Fixture batch listener", 1, new Effect(EffectKind.LifeGain, Trigger.TokenBatchEntered, 1));
        Play([GoldfishShippedRuleTests.ShippedCard("Archmage Emeritus"), GoldfishShippedRuleTests.ShippedCard("Storm-Kiln Artist"),
            Instant with { Name = "Galvanic Iteration" }, Instant,
            Creature("Veyran, Voice of Duality", 2), Creature("Harmonic Prodigy", 1), batchListener], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            if (veyran)
            {
                PutIntoPlay(player, 5);
            }

            if (prodigy)
            {
                PutIntoPlay(player, 6);
            }

            PutIntoPlay(player, 7);
            int initialHand = player.Hand.Count;
            double initialLife = player.Driver.Life;
            Assert.True(player.Cast(3));
            Assert.True(player.Cast(4));
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(triggers, player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(initialHand + triggers - 2, player.Hand.Count);
            Assert.Equal(initialLife + 3, player.Driver.Life);
        });
    }

    /// <summary>Veyran repeats a life-gain effect as two separate life-gain events.</summary>
    [Theory]
    [InlineData(false, 2, 1)]
    [InlineData(true, 4, 2)]
    public void ApplyMagecraft_LifeGainWithOptionalVeyran_ResolvesEachRepetition(bool veyran, int life, int events)
    {
        GoldfishCard veyranCard = Profile(Card("Veyran, Voice of Duality", "Legendary Creature — Efreet Wizard",
            "Magecraft — Whenever you cast or copy an instant or sorcery spell, Veyran, Voice of Duality gets +1/+1 until end of turn.\n"
            + "If you casting or copying an instant or sorcery spell causes a triggered ability of a permanent you control to trigger, that ability triggers an additional time.",
            "{1}{U}{R}", 3)).Library[0];
        GoldfishCard source = Creature("Fixture magecraft source", 1, new Effect(EffectKind.LifeGain, Trigger.Magecraft, 2));
        GoldfishCard listener = Creature("Fixture life-gain listener", 1, new Effect(EffectKind.Draw, Trigger.LifeGained, 1));
        Play([source, listener, Instant, veyranCard], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            if (veyran)
            {
                PutIntoPlay(player, 4);
            }

            double initialLife = player.Driver.Life;
            int initialHand = player.Hand.Count;
            Assert.True(player.Cast(3));
            Assert.Equal(initialLife + life, player.Driver.Life);
            Assert.Equal(initialHand - 1 + events, player.Hand.Count);
        });
    }

    /// <summary>Harmonic Prodigy repeats magecraft only for a Wizard or Shaman.</summary>
    [Theory]
    [InlineData("Wizard", 2)]
    [InlineData("Shaman", 2)]
    [InlineData("Cleric", 1)]
    public void MagecraftRepetitions_HarmonicProdigy_DoublesOnlyWizardsAndShamans(string subtype, int repetitions)
    {
        GoldfishCard prodigy = Profile(Card("Harmonic Prodigy", "Creature — Human Wizard",
            "Prowess\nIf an ability of a Shaman or another Wizard you control triggers, that ability triggers an additional time.",
            "{1}{R}", 2)).Library[0];
        GoldfishCard source = Creature("Fixture magecraft source", 1,
            new Effect(EffectKind.Draw, Trigger.Magecraft, 1)) with
        {
            CreatureSubtypes = [subtype],
        };
        Play([source, prodigy, Instant], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);

            int initialHand = player.Hand.Count;
            Assert.True(player.Cast(3));
            Assert.Equal(initialHand - 1 + repetitions, player.Hand.Count);
        });
    }

    /// <summary>Magecraft drain qualifies for unlimited spell casts but not creature deaths.</summary>
    [Theory]
    [InlineData(GoldfishComboResult.SpellCast, true)]
    [InlineData(GoldfishComboResult.CreatureDies, false)]
    public void PaysOff_MagecraftDrain_RequiresUnlimitedSpellCasts(GoldfishComboResult result, bool paysOff)
    {
        GoldfishCard piece = Spell("Fixture combo piece", 0);
        GoldfishCard payoff = Creature("Fixture magecraft payoff", 1,
            new Effect(EffectKind.OpponentLifeLoss, Trigger.Magecraft, 1));
        var combo = new GoldfishCombo([piece.Name], result);

        Assert.Equal(paysOff, combo.Payoffs([piece, payoff]).Any());
    }

    /// <summary>The pilot casts each shipped magecraft creature when its mana is available.</summary>
    [Theory]
    [InlineData("Archmage Emeritus", ManaColor.Blue)]
    [InlineData("Storm-Kiln Artist", ManaColor.Red)]
    public void PilotCastsShippedMagecraftCreature(string name, ManaColor color)
    {
        GoldfishCard creature = GoldfishShippedRuleTests.ShippedCard(name);
        GoldfishCard land = Land with { LandMana = new Mana(color, 1) };
        Play([creature, land, land, land, land], player =>
        {
            for (int id = 2; id <= 5; id++)
            {
                player.EnterLand(id);
            }

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Contains(player.Board, source => source.Id == 1);
        });
    }

    /// <summary>Iteration moves three cards off the top, putting one back on the bottom.</summary>
    [Fact]
    public void Cast_ExpressiveIteration_SeparatesHandExileAndLibrary()
    {
        Play([Instant with { Name = "Expressive Iteration" }], player =>
        {
            int initialHand = player.Hand.Count;
            int remaining = player.Library.Length;
            Assert.True(player.Cast(1));
            Assert.Equal(initialHand, player.Hand.Count);
            Assert.Equal(remaining - 2, player.Library.Length);
            Assert.Contains(8, player.Hand);
            Assert.DoesNotContain(8, player.Library.ToArray());
        });
    }

    /// <summary>Drawing twice with Jace spends one loyalty activation and awards one counter.</summary>
    [Fact]
    public void Activate_JaceDrawsSecondCard_UsesLoyaltyOncePerTurn()
    {
        Play([Blank with { Name = "Jace, Arcane Strategist", IsPermanent = true, StartingLoyalty = 4 },
            Creature("Target", 2)], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            player.Draw(1);
            int hand = player.Hand.Count;
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(hand + 1, player.Hand.Count);
            Assert.Equal(5, player.Board[0].LoyaltyCounters);
            Assert.Equal(1, player.Board[1].PowerCounters);
        });
    }

    /// <summary>A fixed opening hand gives each library card a deterministic id.</summary>
    private static void Play(GoldfishCard[] cards, Action<GoldfishPlayer> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], cards);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat.Player);
                ran = true;
            }
        });
        Assert.True(ran);
    }

    /// <summary>Sets up a permanent without counting a cast.</summary>
    private static void PutIntoPlay(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
