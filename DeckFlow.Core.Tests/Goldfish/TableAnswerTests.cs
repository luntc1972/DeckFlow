using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted tests for held mana and responses to ordinary spells and combat.</summary>
public sealed class TableAnswerTests
{
    /// <summary>Held sources can answer later in the round and stay tapped.</summary>
    [Fact]
    public void FourthTurnDeclinesSpellAndPaysOffTurn()
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [Interaction("Counter target spell."), Island, Body("Temptation", 5, 1)]);
        decks[0] = Deck([Body("Threat", 8, 5)], []);
        TableGame game = Game(decks);
        GoldfishPlayer.Permanent? island = null;
        game.Run(default, seat =>
        {
            if (game.Round != 4)
            {
                return;
            }

            if (seat.Position == 2)
            {
                island = Prepare(seat, 1, 2);
                seat.Player.Hand.Add(3);
                Assert.Equal(4, seat.OwnTurns);
                Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
                Assert.False(island.Tapped);
                Assert.Contains(3, seat.Player.Hand);
            }

            if (seat.Position == 0)
            {
                Assert.False(seat.Player.Cast(0));
                Assert.Equal(1, seat.SpellsCountered);
                seat.Player.CostToPay(0, out int tax);
                Assert.Equal(2, tax);
                Assert.True(island!.Tapped);
                Assert.False(game.Seats[2].Player.Mana.Pay(Spell("Payment", 1).CastingCost, spend: false));
                Assert.DoesNotContain(1, game.Seats[2].Player.Hand);
            }
        });
        Assert.NotNull(island);
    }

    /// <summary>A generic payment uses the other land or declines when it would tap the only persistent source.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenericPaymentPreservesTheReservedColor(bool otherLand)
    {
        GoldfishCard reserveLand = otherLand ? Island : Island with { LandMana = new(Island.LandMana.Colors, 2) };
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [Interaction("Counter target spell."), reserveLand, Land, Body("Creature", 2, 1)]);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (game.Round != 4 || seat.Position != 2)
            {
                return;
            }

            var island = Prepare(seat, 1, 2);
            if (otherLand)
            {
                seat.Player.EnterLand(3, false);
            }

            seat.Player.Hand.Add(4);
            Assert.Equal(otherLand, seat.Player.Policy.CastNext() == GoldfishCastResult.Progress);
            if (otherLand)
            {
                Assert.True(seat.Player.Board.Single(permanent => permanent.Id == 3).Tapped);
            }
            Assert.False(island.Tapped);
        });
    }

    /// <summary>A blocked ritual must let the seat finish casting spells.</summary>
    [Fact]
    public void BlockedRitualDoesNotReportCastingProgress()
    {
        RunRitualTurn(extraLand: false, player =>
        {
            for (int call = 1; call <= 10; call++)
            {
                int[] hand = player.Hand.ToArray();
                var board = player.Board.Select(permanent => (permanent, permanent.Tapped)).ToArray();
                int mana = player.Mana.Available;

                bool cast = player.Policy.CastNext() == GoldfishCastResult.Progress;
                Assert.Contains(1, player.Hand);
                Assert.True(player.Mana.Pay(player.Card(1).CastingCost, spend: false, untappedOnly: true));
                if (!cast)
                {
                    return;
                }

                Assert.True(!hand.SequenceEqual(player.Hand)
                    || !board.SequenceEqual(player.Board.Select(permanent => (permanent, permanent.Tapped)))
                    || mana != player.Mana.Available,
                    $"CastNext returned true on call {call} without changing the hand, board, tapped permanents, or available mana.");
            }

            Assert.Fail("CastNext did not return false within 10 calls.");
        });
    }

    /// <summary>A ritual can fund a creature while two lands stay open for a counterspell.</summary>
    [Fact]
    public void PayableRitualCastsCreatureAndKeepsCounterspellMana()
    {
        RunRitualTurn(extraLand: true, player =>
        {
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.Contains(player.Board, permanent => permanent.Id == 4);
            Assert.Equal(1, Assert.Single(player.Hand));
            Assert.True(player.Mana.Pay(player.Card(1).CastingCost, spend: false, untappedOnly: true));
        });
    }

    /// <summary>Runs the scripted ritual turn so the fixture can observe counterspell timing.</summary>
    private static void RunRitualTurn(bool extraLand, Action<GoldfishPlayer> play)
    {
        GoldfishCard mountain = Land with
        {
            Name = "Mountain",
            LandMana = new(ManaColor.Red, 1),
            LandTypes = ManaColor.Red,
        };
        GoldfishCard ritual = Spell("Ritual", 1) with
        {
            Types = CardType.Instant,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Red)] },
            RitualMana = new Mana(ManaColor.Red, 3),
        };
        GoldfishCard creature = Body("Creature", 2, 2) with
        {
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Red), new Symbol(ManaColor.Red)] },
        };
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [Interaction("Counter target spell.", cost: "{1}{U}"), Island, ritual, creature, mountain, Land]);
        TableGame game = Game(decks);
        bool played = false;
        game.Run(default, seat =>
        {
            if (seat.OwnTurns != 4 || seat.Position != 2)
            {
                return;
            }

            played = true;
            GoldfishPlayer player = seat.Player;
            try
            {
                Prepare(seat, 1, 2);
                player.EnterLand(5, forceTapped: false);
                if (extraLand)
                {
                    player.EnterLand(6, forceTapped: false);
                }

                player.Hand.AddRange([3, 4]);
                Assert.False(player.Mana.Pay(creature.CastingCost, spend: false));
                play(player);
            }
            finally
            {
                player.Hand.Clear();
            }
        });
        Assert.True(played, "The scripted seat did not reach its fourth turn.");
    }

    /// <summary>The first commander cast can spend the reserve, but a later cast cannot.</summary>
    [Fact]
    public void FirstCommanderCastReleasesTheReserve()
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Body("Commander", 5, 1)], [Interaction("Counter target spell."), Island]);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (game.Round != 4 || seat.Position != 2)
            {
                return;
            }

            var island = Prepare(seat, 1, 2);
            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            Assert.True(island.Tapped);
            Assert.True(seat.Player.CommanderInPlay[0]);
            Assert.Contains(1, seat.Player.Hand);
            seat.Player.RemoveFromBoard(seat.Player.Board[^1]);
            island.Tapped = false;
            seat.Player.EnterLand(2, false);
            seat.Player.EnterLand(2, false);
            Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
        });
        game.Seats[2].Player.CostToPay(0, out int tax);
        Assert.Equal(2, tax);
    }

    /// <summary>Only the first legal answer in table turn order is used.</summary>
    [Theory]
    [InlineData("Counter target creature spell.", false, true)]
    [InlineData("Counter target noncreature spell.", false, false)]
    [InlineData("Counter target spell with mana value 4 or less.", false, false)]
    [InlineData("Counter target spell unless its controller pays {3}.", false, true)]
    [InlineData("Counter target spell.", true, false)]
    public void FirstLegalCounterPays(string first, bool uncounterable, bool firstPays)
    {
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Body("Threat", 8, 5) with { OracleText = uncounterable ? "This spell can't be countered." : "" }], []);
        decks[0] = Deck([Blank], [Interaction(first), Island]);
        decks[3] = Deck([Blank], [Interaction("Counter target spell."), Island]);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            AddCreature(seat, Body("Previous threat", 7, 0));
            var firstIsland = Prepare(game.Seats[0], 1, 2);
            var secondIsland = Prepare(game.Seats[3], 1, 2);
            Assert.Equal(uncounterable, seat.Player.Cast(0));
            Assert.Equal(firstPays, firstIsland.Tapped);
            Assert.Equal(!uncounterable && !firstPays, secondIsland.Tapped);
            Assert.Equal(uncounterable ? 0 : 1, seat.SpellsCountered);
            Assert.Equal(firstPays ? 1 : 0, game.Seats[0].CounterspellsUsed);
            Assert.Equal(!uncounterable && !firstPays ? 1 : 0, game.Seats[3].CounterspellsUsed);
        });
    }

    /// <summary>Either targeted removal stops lethal damage instantly or its sorcery timing prevents the response.</summary>
    [Theory]
    [InlineData("Instant", true)]
    [InlineData("Sorcery", false)]
    public void OnlyInstantRemovalAnswersLethalCombat(string type, bool answered)
    {
        GoldfishDeck[] decks = Create();
        decks[0] = Deck([Blank], [Interaction("Destroy target creature.", type), Island]);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            TableGame.Seat defender = game.Seats[0];
            defender.Life = 5;
            var island = Prepare(defender, 1, 2);
            var largest = AddCreature(seat, Body("Largest", 5, 0));
            var smaller = AddCreature(seat, Body("Smaller", 2, 0));
            TableCombat.Attack(game, seat, [smaller, largest]);

            Assert.Equal(answered, island.Tapped);
            Assert.Equal(answered, largest.Removed);
            Assert.False(smaller.Removed);
            Assert.Equal(answered ? 3d : -2d, defender.Life);
            Assert.Equal(answered, defender.Loss is null);
        });
    }
}
