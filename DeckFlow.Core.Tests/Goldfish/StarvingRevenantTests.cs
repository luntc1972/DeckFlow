using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks Descend 8 and finite Ghost Counsel draws against a scripted table.</summary>
public sealed class StarvingRevenantTests
{
    private static readonly GoldfishCard Niv = Profile(Card("Niv-Mizzet, Ghost Counsel", "Legendary Creature — Spirit Dragon",
        "Whenever you gain life, you may pay that much life. If you do, draw that many cards."
        + "\n{T}: Each opponent loses 1 life and you gain 1 life.", "{2}{W}{W}{B}{B}", 6))
        .Library.Single(c => c.Name == "Niv-Mizzet, Ghost Counsel");

    private static readonly GoldfishCard Revenant = Profile(Card("Starving Revenant", "Creature — Spirit Horror",
        "When this creature enters, surveil 2. Then for each card you put on top of your library, you draw a card and you lose 3 life."
        + "\nDescend 8 — Whenever you draw a card, if there are eight or more permanent cards in your graveyard, target opponent loses 1 life and you gain 1 life.",
        "{2}{B}{B}", 4)).Library.Single(c => c.Name == "Starving Revenant");

    private static readonly GoldfishCard Skirge = Profile(Card("Skirge Familiar", "Creature — Phyrexian Imp",
        "Discard a card: Add {B}.", "{4}{B}", 3)).Library.Single(c => c.Name == "Skirge Familiar");

    private static readonly GoldfishCard Ulamog = Profile(Card("Ulamog, the Infinite Gyre", "Legendary Creature — Eldrazi",
        GoldfishGraveyardShuffleTests.Printed, "{11}", 11)).Library.Single(card => card.Name == "Ulamog, the Infinite Gyre");

    /// <summary>Reproduces the catalog credit without a qualifying graveyard or draw event.</summary>
    [Fact]
    public void CheckCombo_RevenantWithoutDescend_DoesNotWin()
    {
        Play((game, seat) =>
        {
            seat.Player.Policy.CheckCombo();
            Assert.False(game.Finished);
            seat.Player.Draw(1);
            Assert.All(game.Seats, s => Assert.Equal(40, s.Life));
        });
    }

    /// <summary>Combines chosen, mana and batch discards. The same land name represents separate cards.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Draw_MixedDiscards_DrainsOnlyAfterEightPermanentCards(bool eighthPermanent)
    {
        Play((game, seat) =>
        {
            GoldfishPlayer player = seat.Player;
            foreach (var opponent in game.Seats.Where(s => s != seat))
            {
                opponent.Life = 1;
            }

            player.DiscardCard(2);
            player.DiscardCard(2);
            // Keep the mana source beyond the initial surveil so it cannot add to Descend.
            const int sourceId = 13;
            player.SetAside(player.Library.IndexOf(sourceId));
            player.Resolve(sourceId);
            var source = Assert.Single(player.Board, piece => piece.Id == sourceId);
            Assert.True(player.ActivateDiscardMana(source, Assert.Single(source.Card.Effects), 3));
            player.DiscardCards(6);
            player.Policy.CheckCombo();
            Assert.False(game.Finished);
            int remaining = player.Library.Length;
            player.Draw(1);
            Assert.Equal(eighthPermanent, game.Finished);
            Assert.Equal(eighthPermanent ? TableLossCause.Drain : (TableLossCause?)null, game.WinCause);
            Assert.InRange(remaining - player.Library.Length, eighthPermanent ? 3 : 1, eighthPermanent ? 4 : 1);
        }, eighthPermanent ? Land : Blank with { HasLandFace = true }, Blank, Blank, Blank, Skirge);
    }

    /// <summary>The default queue must find a legal target before either half of the drain happens.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_ProtectedOpponents_DrainsOnlyAnEligibleTarget(bool allProtected)
    {
        Play((game, seat) =>
        {
            game.Seats[0].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            game.Seats[1].ProtectedUntilUntap = allProtected;
            seat.Player.DiscardCards(8);
            seat.Player.MillFromTop(seat.Player.Library.Length - 1);
            seat.Player.Draw(1);

            Assert.Equal(40, game.Seats[0].Life);
            Assert.Equal(40, game.Seats[3].Life);
            Assert.Equal(allProtected ? 40 : 39, game.Seats[1].Life);
            Assert.Equal(allProtected ? 40 : 41, seat.Life);
        });
    }

    /// <summary>One draw cannot kill the table if there are too few cards for the next trigger.</summary>
    [Fact]
    public void Draw_OneCardLeft_DrainsOneOpponentOnce()
    {
        Play((game, seat) =>
        {
            GoldfishPlayer player = seat.Player;
            player.DiscardCards(8);
            player.MillFromTop(player.Library.Length - 1);
            player.Draw(1);
            Assert.Equal(41, seat.Life);
            Assert.Equal(119, game.Seats.Where(s => s != seat).Sum(s => s.Life));
            Assert.False(game.Finished);
        });
    }

    /// <summary>Surveil, cleanup, and a sacrifice count. Returning a land to hand does not.</summary>
    [Fact]
    public void DiscardToHandSize_SurveilAndSacrifice_CombinesPermanentCards()
    {
        Play((game, seat) =>
        {
            var player = seat.Player;
            Assert.Equal(49, player.Library.Length);
            player.DiscardCards(4);
            int land = player.Hand[0];
            player.Hand.Remove(land);
            player.EnterLand(land);
            player.ReturnToHand(player.Board[^1]);
            player.Hand.Remove(land);
            player.EnterLand(land);
            player.Remove(player.Board[^1]);
            Assert.False(player.HasDescend(8));
            player.Draw(5);
            player.DiscardToHandSize();
            Assert.True(player.HasDescend(8));
        }, Land, Land, Land, Land, Land, Land, Land, Land);
    }

    /// <summary>The pilot may use a live Skirge before Niv taps, only when the full shortfall is available.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_SkirgeCanEnableDescend_DiscardsOnlyEnoughSparePermanents(bool enough)
    {
        Play((game, seat) =>
        {
            var player = seat.Player;
            Assert.True(player.Hand.Remove(9));
            player.Resolve(9);
            Assert.True(player.Policy.IsPiece(1));
            foreach (var opponent in game.Seats.Where(s => s != seat))
            {
                opponent.Life = 2;
            }

            player.Policy.Activate();
            Assert.Equal(enough ? 7 : 0, player.DiscardManaActivations);
            Assert.Equal(enough, game.Finished);
        }, Skirge, enough ? Land : Blank, Blank);
    }

    /// <summary>Discarding the graveyard shuffler invalidates the threshold for later draws.</summary>
    [Fact]
    public void DiscardCard_Ulamog_ClearsDescend()
    {
        Play((game, seat) =>
        {
            var player = seat.Player;
            for (int id = 2; id <= 8; id++)
            {
                player.DiscardCard(id);
            }

            Assert.True(player.HasDescend(8));
            player.DiscardCard(9);
            Assert.False(player.HasDescend(8));
        }, Ulamog, Land, Blank);
    }

    /// <summary>A shuffle clears all cards moved at once, regardless of library order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MillFromTop_UlamogAndEightLandsTogether_ClearsWholeBatch(bool first)
    {
        Play((game, seat) =>
        {
            seat.Player.MillFromTop(9);
            Assert.False(seat.Player.HasDescend(8));
        }, Land, Blank, Blank, first ? Ulamog : Land, Land, Land, Land, Land, Land, Land, Land, first ? Land : Ulamog);
    }

    /// <summary>Opens on Revenant and six lands, draws two more cards and resolves the pair.</summary>
    private static void Play(Action<TableGame, TableGame.Seat> check, GoldfishCard? eighth = null, params GoldfishCard[] rest)
    {
        var decks = Create();
        decks[2] = Deck([Niv with { HasHaste = true }], [Revenant, Land, Land, Land, Land, Land, Land, Land, eighth ?? Land, .. rest],
            new GoldfishCombo([Revenant.Name, Niv.Name]));
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool checkedTurn = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            player.Draw(2);
            Assert.True(player.Hand.Remove(1));
            player.Resolve(0);
            player.Resolve(1);
            check(game, seat);
            checkedTurn = true;
        });
        Assert.True(checkedTurn);
    }
}
