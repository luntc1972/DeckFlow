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
    [Fact]
    public void Cast_GalvanicIterationAndMagecraft_TriggersCopiesWithoutExtraCasts()
    {
        Play([Creature("Archmage Emeritus", 2), Creature("Storm-Kiln Artist", 2),
            Instant with { Name = "Galvanic Iteration" }, Instant], player =>
        {
            PutIntoPlay(player, 1);
            PutIntoPlay(player, 2);
            int initialHand = player.Hand.Count;
            Assert.True(player.Cast(3));
            Assert.True(player.Cast(4));
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(3, player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(initialHand + 1, player.Hand.Count);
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
