using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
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
