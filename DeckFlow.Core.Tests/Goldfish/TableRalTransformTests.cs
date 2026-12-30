using DeckFlow.Core.Goldfish;
using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Mana = DeckFlow.Core.Goldfish.GoldfishCard.Mana;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Actual casts and coin outcomes for the native double-faced commander.</summary>
public sealed class TableRalTransformTests
{
    private const string Front = "Ral, Monsoon Mage";
    private const string Back = "Ral, Leyline Prodigy";
    private const string FullName = Front + " // " + Back;

    private static readonly GoldfishCard Ral = Profile(new ScryfallCardData
    {
        Name = FullName,
        Cmc = 2,
        TypeLine = "Legendary Creature // Legendary Planeswalker",
        Layout = "transform",
        CardFaces =
        [
            new ScryfallFaceData
            {
                Name = Front, TypeLine = "Legendary Creature — Human Wizard", ManaCost = "{1}{R}", Power = "1", Toughness = "3",
                OracleText = "Instant and sorcery spells you cast cost {1} less to cast.\n"
                    + "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
                    + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.",
            },
            new ScryfallFaceData
            {
                Name = Back, TypeLine = "Legendary Planeswalker — Ral", Loyalty = "2",
                OracleText = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.\n"
                    + "+1: Until your next turn, instant and sorcery spells you cast cost {1} less to cast.",
            }
        ],
    }).Library.Single(card => card.Name == FullName);

    /// <summary>Both a pre-entry cast and the countered cast count for Ral's entry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_RalFlipFromCounteredSpell_UsesActualCastCountAndNewPermanent(bool heads)
    {
        int flips = 0;
        TableGame game = Game(() =>
        {
            flips++;
            return heads;
        });

        game.Run(default, active =>
        {
            if (game.Turn == 5 && heads)
            {
                Assert.Equal(Back, Assert.Single(active.Player.Board).Card.Name);
                return;
            }

            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Hand.Clear();
            player.Hand.AddRange([1, 2]);
            player.Mana.Float(new Mana(ManaColor.Red | ManaColor.Blue, 10));
            Assert.True(PayAndCast(player, 1));
            Assert.True(PayAndCast(player, 0));
            var old = Assert.Single(player.Board);
            GoldfishEffects.AddPowerCounters(player, old, 2);

            var defender = game.Seats[1].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.Mana.Float(new Mana(ManaColor.Blue, 2));
            Assert.False(PayAndCast(player, 2));
            Assert.Equal(1, active.SpellsCountered);
            Assert.Equal(1, flips);
            Assert.Equal(0, active.CommanderRemovals);
            Assert.True(player.CommanderInPlay[0]);
            var current = Assert.Single(player.Board);
            Assert.Equal(0, current.Id);

            if (heads)
            {
                Assert.True(old.Removed);
                Assert.NotSame(old, current);
                Assert.Equal(FullName, old.Card.Name);
                Assert.Equal(Back, current.Card.Name);
                Assert.Equal(4, current.LoyaltyCounters);
                Assert.Equal(0, current.PowerCounters);
                Assert.False(current.Creature);
                Assert.True(current.Card.IsPlaneswalker);
                Assert.Equal(1, player.CostToPay(1, out _).Generic);
                player.Proliferate();
                Assert.Equal(5, current.LoyaltyCounters);
            }
            else
            {
                Assert.Same(old, current);
                Assert.Equal(39, active.Life);
                Assert.Equal(2, current.PowerCounters);
            }
        });
    }

    /// <summary>An instant cast during another player's turn never flips Ral's coin.</summary>
    [Fact]
    public void Cast_OpponentsTurn_DoesNotFlip()
    {
        int flips = 0;
        TableGame game = Game(() =>
        {
            flips++;
            return true;
        });
        game.Run(default, active =>
        {
            var player = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                player.Resolve(0);
            }

            if (game.Turn == 2)
            {
                player.Hand.Clear();
                player.Hand.Add(1);
                player.Mana.Float(new Mana(ManaColor.Blue, 2));
                Assert.True(PayAndCast(player, 1));
                Assert.Equal(FullName, Assert.Single(player.Board).Card.Name);
                Assert.Equal(0, flips);
            }
        });
    }

    /// <summary>A second pending ability retains the old source after Ral returns.</summary>
    [Fact]
    public void Resolve_PendingRalTriggers_AfterReturnSecondTriggerStillDealsDamage()
    {
        var coins = new Queue<bool>([true, false]);
        TableGame game = Game(coins.Dequeue);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Resolve(0);
            var old = Assert.Single(player.Board);
            player.QueueTrigger(GoldfishCard.Trigger.InstantOrSorceryCast);
            player.QueueTrigger(GoldfishCard.Trigger.InstantOrSorceryCast);

            player.Draw(0);

            Assert.Equal(39, active.Life);
            Assert.Empty(coins);
            Assert.True(old.Removed);
            Assert.Equal(Back, Assert.Single(player.Board).Card.Name);
        });
    }

    /// <summary>Pays the card's current cost and casts it through the normal player path.</summary>
    private static bool PayAndCast(GoldfishPlayer player, int id)
    {
        Assert.True(player.Mana.Pay(player.CostToPay(id, out int tax), tax));
        return player.Cast(id);
    }

    /// <summary>Creates a deterministic table for Ral's discounts and transformation.</summary>
    private static TableGame Game(Func<bool> coin)
    {
        var decks = TableTestDecks.Create();
        var cheap = Read("Cheap spell", "Instant", "", "{1}{U}", 2);
        var expensive = Read("Expensive spell", "Sorcery", "", "{4}{U}", 5);
        var counter = Read("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);
        decks[0] = Deck([Ral], [cheap, expensive]);
        decks[1] = Deck([Blank], [counter]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, CoinFlip = coin });
    }

    /// <summary>Profiles a spell or face used by the Ral fixture.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost, int manaValue) =>
        Profile(Card(name, type, text, cost, manaValue)).Library.Single(card => card.Name == name);
}
