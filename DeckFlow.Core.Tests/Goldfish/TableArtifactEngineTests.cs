using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Board and seed requirements for exact artifact engines.</summary>
public sealed class TableArtifactEngineTests
{
    private static readonly GoldfishCard Lonis = new()
    {
        Name = "Lonis, Genetics Expert",
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        Toughness = 3,
        OracleText = "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.\n"
            + "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.",
    };

    private static readonly GoldfishCard Extruder = new()
    {
        Name = "Extruder",
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Artifact | CardType.Creature,
        Toughness = 3,
        OracleText = "Echo {4}\nSacrifice an artifact: Put a +1/+1 counter on target creature.",
    };

    private static readonly GoldfishCard Altar = new()
    {
        Name = "Altar of the Brood",
        IsPermanent = true,
        Types = CardType.Artifact,
        OracleText = "Whenever another permanent you control enters, each opponent mills a card.",
    };

    private static readonly GoldfishCard Ballista = new()
    {
        Name = "Walking Ballista",
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Artifact | CardType.Creature,
        Toughness = 0,
        CastingCost = new Cost { HasX = true },
        OracleText = "This creature enters with X +1/+1 counters on it.\n"
            + "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
    };

    private static readonly GoldfishCard Ulamog = new()
    {
        Name = "Ulamog, the Infinite Gyre",
        OracleText = "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.",
    };

    /// <summary>A Clue pays for every iteration, which adds a counter to Ballista and returns the Clue.</summary>
    [Theory]
    [InlineData(1, true, true, true, true)]
    [InlineData(1, true, true, true, false)]
    [InlineData(0, true, true, false, false)]
    [InlineData(1, false, true, false, false)]
    [InlineData(1, true, false, false, false)]
    public void CheckBoardCombo_LonisExtruderBallista_RequiresSeedAndPayoff(int clues, bool hasBallista, bool currentExtruder, bool wins, bool useStack)
    {
        TableGame game = CreateGame(Ballista, pilot: useStack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var lonis = Add(active.Player, Lonis, 1);
            Add(active.Player, Extruder, 2, currentExtruder ? game.Turn : 0);
            if (hasBallista)
            {
                var ballista = Add(active.Player, Ballista, 3);
                ballista.PowerCounters = 1;
                ballista.Power = 1;
            }

            active.Player.SetTokenCount(GoldfishTokenType.Clue, clues);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins ? 1 : (int?)null, active.FirstCatalogComboAttemptTurn);
            Assert.Equal(wins ? 11 : 0, lonis.PowerCounters);
            Assert.Equal(clues, active.Player.TokenCount(GoldfishTokenType.Clue));
            Assert.Equal(wins, game.Seats.Where(seat => seat != active).All(seat => seat.Loss is not null));
        });

        Assert.Equal(wins, game.Winner == game.Seats[0]);
        if (wins)
        {
            Assert.Equal(TableLossCause.Combo, game.WinCause);
            Assert.True(game.WonByWalkingBallista);
        }
    }

    /// <summary>Milling preserves life until the next failed draw and cannot skip a reshuffle in the library.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CheckBoardCombo_LonisExtruderAltar_MillsOnlyWhenSafe(bool reshuffler, bool refill)
    {
        TableGame game = CreateGame(Altar, reshuffler);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(active.Player, Lonis, 1);
            Add(active.Player, Extruder, 2);
            Add(active.Player, Altar, 3);
            active.Player.SetTokenCount(GoldfishTokenType.Clue, 1);
            var opponents = game.Seats.Where(seat => seat != active).ToArray();
            int[] before = opponents.Select(seat => seat.Player.Library.Length).ToArray();
            active.Player.Policy.CheckBoardCombo();
            Assert.All(opponents, seat => Assert.Null(seat.Loss));
            Assert.Equal(1, active.Player.TokenCount(GoldfishTokenType.Clue));
            Assert.Equal(reshuffler ? before : new int[3], opponents.Select(seat => seat.Player.Library.Length));
            if (!reshuffler)
            {
                if (refill)
                {
                    opponents[0].Player.PutOnTop(1);
                    opponents[0].Player.Draw(1);
                    Assert.Null(opponents[0].Loss);
                }

                opponents[0].Player.Draw(1);
                Assert.Equal(TableLossCause.EmptyLibrary, opponents[0].Loss?.Cause);
                Assert.Equal(refill ? null : (int?)active.Position, opponents[0].Loss?.ResponsibleSeat);
                Assert.Null(opponents[1].Loss);
                opponents[1].Player.Draw(1);
                opponents[2].Player.Draw(1);
            }
        });

        if (!reshuffler)
        {
            Assert.Equal(TableLossCause.Combo, game.WinCause);
        }
    }

    private const string OrchardMana = "{T}: Add one mana of any color that a land an opponent controls could produce.";

    /// <summary>Opponent lands can supply mana without interfering with the loop. Additional effects still matter.</summary>
    [Theory]
    [InlineData("This land enters tapped.\nWhen this land enters, you gain 1 life.\n{T}: Add {G} or {U}.", true, false, true)]
    [InlineData("This land enters tapped unless you have two or more opponents.\nYou have hexproof.", false, true, false)]
    [InlineData(OrchardMana, true, false, true)]
    [InlineData(OrchardMana, false, true, true)]
    [InlineData("This land enters tapped unless you have two or more opponents.\n{T}: Add {G} or {U}.", false, false, true)]
    [InlineData("({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)", true, true, true)]
    [InlineData(OrchardMana + "\n{T}: Destroy target artifact.", true, true, false)]
    [InlineData(OrchardMana + " You gain 1 life.", false, false, false)]
    [InlineData(OrchardMana + "\nEach land is a Forest in addition to its other land types.", false, true, false)]
    public void CheckBoardCombo_OpposingLand_RequiresSafeBattlefieldEffects(string text, bool mill, bool useStack, bool allowed)
    {
        var payoff = mill ? Altar : Ballista;
        TableGame game = CreateGame(payoff, pilot: useStack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(active.Player, Lonis, 1);
            Add(active.Player, Extruder, 2);
            var converter = Add(active.Player, payoff, 3);
            if (!mill)
            {
                converter.PowerCounters = 1;
                converter.Power = 1;
            }

            active.Player.SetTokenCount(GoldfishTokenType.Clue, 1);
            Add(game.Seats[1].Player, Land with { Name = "Opponent land", IsBasicLand = false, OracleText = text }, 1);
            var opponents = game.Seats.Where(seat => seat != active).ToArray();
            foreach (var opponent in opponents)
            {
                opponent.Life = 4;
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Equal(allowed ? 1 : (int?)null, active.FirstCatalogComboAttemptTurn);
            Assert.All(opponents, opponent =>
            {
                Assert.Equal(allowed && !mill, opponent.Loss is not null);
                if (mill)
                {
                    Assert.Equal(allowed, opponent.Player.Library.Length == 0);
                }
            });
        });
    }

    /// <summary>Affordable instant removal can interrupt the engine before it generates counters.</summary>
    [Fact]
    public void CheckBoardCombo_LonisExtruderBallista_RemovalStopsLoop()
    {
        var answer = Profile(Card("Opponent answer", "Instant", "Destroy target artifact.", "{1}", 1))
            .Library.Single(card => card.Name == "Opponent answer");
        TableGame game = CreateGame(Ballista, answer: answer);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var lonis = Add(active.Player, Lonis, 1);
            Add(active.Player, Extruder, 2);
            var ballista = Add(active.Player, Ballista, 3);
            ballista.PowerCounters = 1;
            ballista.Power = 1;
            active.Player.SetTokenCount(GoldfishTokenType.Clue, 1);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            var defender = game.Seats[1].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.EnterLand(2, false);
            active.Player.Policy.CheckBoardCombo();

            Assert.Equal(1, active.CombosStopped);
            Assert.Empty(defender.Hand);
            Assert.Equal(0, lonis.PowerCounters);
            Assert.Equal(1, ballista.PowerCounters);
            Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(4, seat.Life));
        });
    }

    /// <summary>Builds a deterministic Lonis and Extruder table with the selected payoff and optional opposing answer or reshuffler.</summary>
    private static TableGame CreateGame(GoldfishCard payoff, bool reshuffler = false, GoldfishCard? answer = null, GoldfishStackPilot? pilot = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Lonis, Extruder, payoff], new GoldfishCombo([Lonis.Name, Extruder.Name], GoldfishComboResult.None));
        if (reshuffler)
        {
            decks[1] = Deck([Blank], Enumerable.Repeat(Ulamog, 10).ToArray());
        }
        else if (answer is not null)
        {
            decks[1] = Deck([Blank], [answer, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
    }

    /// <summary>Places a test permanent on the battlefield with its requested entry time.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int id, int? entered = null)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, entered ?? player.Driver.Turn, card.IsLand, false, 0);
        player.Board.Add(permanent);
        return permanent;
    }
}
