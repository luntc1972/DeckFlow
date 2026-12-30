using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted combo windows and their outcomes.</summary>
public sealed class TableComboTests
{
    /// <summary>An answer stops the attempt, and the last cast resolves if removal answered an earlier piece.</summary>
    [Theory]
    [InlineData("Counter target spell.", true)]
    [InlineData("Destroy target artifact.", false)]
    public void LastPieceCanBeAnswered(string wording, bool countered)
    {
        GoldfishCard first = Piece("First");
        GoldfishCard last = Piece("Last");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [first, last, Island], new GoldfishCombo([first.Name, last.Name]));
        decks[0] = Deck([Blank], [Interaction(wording), Island]);
        TableGame game = Game(decks);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var answerLand = Prepare(game.Seats[0], 1, 2);
            var comboLand = Prepare(seat, 1, 3);
            seat.Player.EnterLand(3, false);
            seat.Player.Hand.Add(2);

            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());

            Assert.False(game.Finished);
            Assert.True(comboLand.Tapped);
            Assert.True(answerLand.Tapped);
            Assert.Equal(1, seat.CombosStopped);
            Assert.Equal(1, seat.FirstCatalogComboAttemptTurn);
            Assert.Equal(countered ? 1 : 0, seat.SpellsCountered);
            Assert.Equal(countered ? 1 : 0, game.Seats[0].CounterspellsUsed);
            Assert.DoesNotContain(2, seat.Player.Hand);
            Assert.Equal(countered ? 1 : 2, Assert.Single(seat.Player.Board, piece => !piece.Land).Id);
        });
    }

    /// <summary>A fully assembled combo wins before the turn's land drop, with the responsible seat recorded.</summary>
    [Fact]
    public void BoardComboWinsAtMainPhaseStart()
    {
        GoldfishCard first = Piece("First");
        GoldfishCard last = Piece("Last");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [first, last, Island], new GoldfishCombo([first.Name, last.Name]));
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            Assert.Equal(2, seat.Position);
            seat.Player.Hand.Clear();
            seat.Player.Hand.Add(3);
            seat.Player.Resolve(1);
            seat.Player.Resolve(2);

            seat.Player.PlayOwnTurn();

            Assert.True(game.Finished);
            Assert.Same(seat, game.Winner);
            Assert.Equal(TableLossCause.Combo, game.WinCause);
            Assert.DoesNotContain(seat.Player.Board, piece => piece.Land);
            Assert.All(game.Seats.Where(opponent => opponent != seat),
                opponent => Assert.Equal(new TableLoss(TableLossCause.Combo, 2, 1), opponent.Loss));
        });
        Assert.Equal(1, game.Turn);
    }

    /// <summary>After instant removal interrupts a board combo, a replacement can win on the next own turn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StoppedBoardComboCanWinNextTurn(bool castNext)
    {
        GoldfishCard first = Piece("First");
        GoldfishCard last = Piece("Last");
        GoldfishDeck[] decks = Create();
        decks[2] = Deck([Blank], [first, last, first, Island], new GoldfishCombo([first.Name, last.Name]));
        decks[0] = Deck([Blank], [Interaction("Destroy target artifact."), Island]);
        TableGame game = Game(decks);

        game.Run(default, seat =>
        {
            if (seat.Position != 2)
            {
                return;
            }

            if (game.Round == 1)
            {
                Prepare(game.Seats[0], 1, 2);
                seat.Player.Hand.Clear();
                seat.Player.Resolve(1);
                seat.Player.Resolve(2);
                if (castNext)
                {
                    Assert.Equal(GoldfishCastResult.None, seat.Player.Policy.CastNext());
                }
                else
                {
                    seat.Player.Policy.CheckBoardCombo();
                }

                Assert.Equal(1, seat.CombosStopped);
                Assert.False(game.Finished);
                Assert.Equal(2, Assert.Single(seat.Player.Board).Id);
            }
            else
            {
                Prepare(seat, 3, 4);
                Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
                Assert.Same(seat, game.Winner);
                Assert.Equal(1, seat.CombosStopped);
            }
        });
        Assert.Equal(2, game.Round);
    }

    /// <summary>Creates an artifact permanent to serve as a card in a scripted combo.</summary>
    private static GoldfishCard Piece(string name) => Spell(name, 1) with { IsPermanent = true, Types = CardType.Artifact };
}
