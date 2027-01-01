using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises the exact Bill and Lonis engines with Walking Ballista and Altar of the Brood.</summary>
public sealed class TableBillLonisTests
{
    private static readonly GoldfishCard Bill = TableTestDecks.Engine("Bristly Bill, Spine Sower", "Creature",
        "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature."
        + "\n{3}{G}{G}: Double the number of +1/+1 counters on each creature you control.", "{1}{G}", 2) with
    {
        Power = 2,
        Toughness = 2,
    };

    private static readonly GoldfishCard Lonis = TableTestDecks.Lonis with { Power = 1, Toughness = 3 };

    private static readonly GoldfishCard Manufactor = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Academy Manufactor", "Artifact Creature",
            "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3)
        with
        {
            Power = "1",
            Toughness = "3",
        }).Library, card => card.Name == "Academy Manufactor");

    private static GoldfishCard Jaheira => GoldfishJaheiraTests.Jaheira;

    private static readonly GoldfishCard Ballista = Body("Walking Ballista", 0, 0) with
    {
        Types = CardType.Artifact | CardType.Creature,
        Toughness = 0,
        CounterDamage = TableTestDecks.CounterDamage(true),
        CastingCost = new Cost { HasX = true },
        OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature."
            + "\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
    };

    private static readonly GoldfishCard Altar = Spell("Altar of the Brood", 1) with
    {
        IsPermanent = true,
        Types = CardType.Artifact,
        OracleText = "Whenever another permanent you control enters, each opponent mills a card.",
        Effects = [new Effect(EffectKind.MillOpponents, Trigger.OtherPermanentEnters, 1)],
    };

    private static readonly GoldfishCard Forest = Land with
    {
        Name = "Forest",
        LandMana = new Mana(ManaColor.Green, 1),
        LandTypes = ManaColor.Green,
    };

    /// <summary>Checks that a real mana payment, enough Lonis counters, and a seeded Ballista are required for the damage finish.</summary>
    [Theory]
    [InlineData(true, 5, 2, 3, 1, true, true)]
    [InlineData(true, 5, 2, 3, 1, true, false)]
    [InlineData(false, 5, 2, 3, 1, true, false)]
    [InlineData(true, 4, 2, 3, 1, false, false)]
    [InlineData(false, 5, 1, 4, 1, false, false)]
    [InlineData(true, 5, 2, 2, 1, false, false)]
    [InlineData(false, 5, 2, 3, 0, false, false)]
    public void CheckBoardCombo_BillLonisBallista_RequiresFundedSeed(
        bool manufactor, int counters, int green, int white, int ballistaCounters, bool wins, bool useStack)
    {
        TableGame game = CreateGame(manufactor, Ballista, green, white, pilot: useStack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            PlaceEngine(active, counters, ballistaCounters, green + white);
            foreach (TableGame.Seat opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 2;
                opponent.Player.Hand.Clear();
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins ? 1 : (int?)null, active.FirstCatalogComboAttemptTurn);
            Assert.Equal(wins, game.Seats.Where(seat => seat != active).All(seat => seat.Loss is not null));
            Assert.Equal(wins ? 5 : 0, active.Player.Board.Count(permanent => permanent.Land && permanent.Tapped));
            Assert.Equal(wins ? 35 : 0, active.Player.TokenCount(GoldfishTokenType.Clue));
            Assert.Equal(wins && manufactor ? 35 : 0, active.Player.TokenCount(GoldfishTokenType.Food));
            Assert.Equal(wins && manufactor ? 25 : 0, active.Player.TokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(wins && !manufactor ? 10 : 0, active.Player.Board.Count(piece =>
                piece.ResourceToken == GoldfishTokenType.Clue && piece.Tapped));
        });
    }

    /// <summary>Verifies that the mill finish leaves opponents alive until they draw and declines libraries with unresolved reshuffles.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false, true)]
    public void CheckBoardCombo_BillLonisAltar_DeclinesReshuffleAndWaitsForADraw(bool manufactor, bool reshuffler, bool rename = false)
    {
        var source = rename ? Altar with { Name = "Mill Stone" } : Altar;
        TableGame game = CreateGame(manufactor, source, 2, 3, reshuffler: reshuffler);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            PlaceEngine(active, 5, 0, 5);
            active.Player.Policy.CheckBoardCombo();

            Assert.Null(game.Winner);
            foreach (TableGame.Seat opponent in game.Seats.Where(seat => seat != active))
            {
                Assert.Null(opponent.Loss);
                if (reshuffler)
                {
                    Assert.True(opponent.Player.Library.Length > 0);
                }
                else
                {
                    Assert.Equal(0, opponent.Player.Library.Length);
                }
            }
        });
    }

    /// <summary>Checks that opposing removal can break the engine after Bill's mana has been spent.</summary>
    [Fact]
    public void CheckBoardCombo_BillLonisOpponentCanBreakThePaidActivation()
    {
        GoldfishCard removal = Interaction("Destroy target creature.", cost: "{W}");
        TableGame game = CreateGame(manufactor: true, Ballista, 2, 3, answer: removal);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            PlaceEngine(active, 5, 1, 5);
            Prepare(game.Seats[1], hand: 1, land: 2);

            active.Player.Policy.CheckBoardCombo();

            Assert.Null(game.Winner);
            Assert.Empty(game.Seats[1].Player.Hand);
            Assert.Equal(1, active.CombosStopped);
            Assert.Equal(5, active.Player.Board.Count(permanent => permanent.Land && permanent.Tapped));
            Assert.Equal(0, active.Player.TokenCount(GoldfishTokenType.Clue));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckBoardCombo_BlueOnlyTokenGrant_CannotPayNextGreenActivation(bool stack)
    {
        // Retain the catalog identity while varying its modeled funding capability.
        var blueOnly = GoldfishJaheiraTests.ReadGrant("U", "blue") with { Name = Jaheira.Name };
        var game = CreateGame(false, Ballista, 2, 3,
            pilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null, tokenGrant: blueOnly);
        bool observed = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            PlaceEngine(active, 5, 1, 5);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 2;
                opponent.Player.Hand.Clear();
            }
            active.Player.Policy.CheckBoardCombo();
            Assert.Null(active.FirstCatalogComboAttemptTurn);
            Assert.DoesNotContain(active.Player.Board, p => p.Land && p.Tapped);
            Assert.All(game.Seats, seat => Assert.Null(seat.Loss));
            observed = true;
        });
        Assert.True(observed);
    }

    /// <summary>Creates a scripted table with the selected fuel variant, seed mana, payoff, and opposing interaction.</summary>
    private static TableGame CreateGame(bool manufactor, GoldfishCard payoff, int green, int white,
        bool reshuffler = false, GoldfishCard? answer = null, GoldfishStackPilot? pilot = null, GoldfishCard? tokenGrant = null)
    {
        GoldfishCard fuel = manufactor ? Manufactor : tokenGrant ?? Jaheira;
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank],
            [Bill, Lonis, fuel, payoff, .. Enumerable.Repeat(Forest, green), .. Enumerable.Repeat(Land, white)],
            new GoldfishCombo([Bill.Name, Lonis.Name, fuel.Name], GoldfishComboResult.ColoredMana));
        if (reshuffler)
        {
            var ulamog = Blank with
            {
                Name = "Ulamog, the Infinite Gyre",
                OracleText = "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.",
            };
            decks[1] = Deck([Blank], Enumerable.Repeat(ulamog, 60).ToArray());
        }
        else if (answer is not null)
        {
            decks[1] = Deck([Blank], [answer, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
    }

    /// <summary>Installs the loop pieces, counters, and lands required by a test case.</summary>
    private static void PlaceEngine(TableGame.Seat seat, int lonisCounters, int payoffCounters, int mana)
    {
        GoldfishPlayer player = seat.Player;
        player.Hand.Clear();
        // Install the initial state without creating landfall or investigation triggers during setup.
        for (int id = 5; id < 5 + mana; id++)
        {
            player.EnterLand(id, forceTapped: false);
        }
        for (int id = 1; id <= 4; id++)
        {
            GoldfishCard card = player.Card(id);
            // The three pieces work while tapped. Neither Bill's ability nor the payoff taps.
            var permanent = new GoldfishPlayer.Permanent(card, id, player.Driver.Turn, false, true, card.Power);
            player.Board.Add(permanent);
            GoldfishEffects.AddPowerCounters(player, permanent, id == 2 ? lonisCounters : id == 4 ? payoffCounters : 0, notify: false);
        }
    }
}
