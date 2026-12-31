using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Finite Walking Ballista casting and table finishes.</summary>
public sealed class TableWalkingBallistaTests
{
    private static readonly GoldfishCard Ballista = new()
    {
        Name = "Walking Ballista",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Artifact | CardType.Creature,
        CastingCost = new Cost { HasX = true },
        OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
    };

    /// <summary>A paid cast needs two mana for one counter.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Cast_WalkingBallistaPaysForX_EntersWithOneCounter(int mana, bool playable)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            player.Mana.Float(new Mana(ManaColor.Colorless, mana));
            bool paid = player.Mana.Pay(player.CostToPay(1, out int tax), tax);
            Assert.Equal(playable, paid);
            if (paid)
            {
                Assert.True(player.Cast(1));
                var permanent = Assert.Single(player.Board, item => item.Card == Ballista);
                Assert.Equal(1, permanent.PowerCounters);
            }
        });
    }

    /// <summary>The table pilot casts Ballista for the highest payable X.</summary>
    [Fact]
    public void CastNext_WalkingBallistaUsesSpareMana_EntersWithPaidCounters()
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            if (!player.Hand.Contains(1))
            {
                player.Hand.Add(1);
            }

            player.Mana.Float(new Mana(ManaColor.Colorless, 9));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            var permanent = Assert.Single(player.Board, item => item.Card == Ballista);
            Assert.Equal(4, permanent.PowerCounters);
            Assert.Equal(1, player.Mana.Available);
        });
    }

    /// <summary>The finite finish spends only the counters needed to eliminate all living opponents.</summary>
    [Theory]
    [InlineData(11, true, false, null)]
    [InlineData(12, false, false, null)]
    [InlineData(12, true, true, null)]
    [InlineData(13, true, true, null)]
    [InlineData(12, true, true, "({T}: Add {G}.)")]
    [InlineData(12, true, true, "({T}: Add {G} or {W}.)")]
    [InlineData(12, true, true, "{T}: Add one mana of any color in your commander's color identity.")]
    [InlineData(12, true, true, "{T}: Add {G}, {W}, or {U}.")]
    [InlineData(12, true, false, "{T}: Add {G}, {W}, or {U}.\n{T}: Tap target creature.")]
    [InlineData(12, true, false, "You have hexproof.")]
    public void CheckBoardCombo_FiniteBallista_UsesCurrentCounters(int counters, bool onBoard, bool wins, string? landText)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var permanent = new GoldfishPlayer.Permanent(Ballista, 1, game.Turn, false, false, counters)
            {
                BaseToughness = 0,
                PowerCounters = counters,
            };
            if (onBoard)
            {
                active.Player.Board.Add(permanent);
            }

            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            if (landText is not null)
            {
                var land = new GoldfishPlayer.Permanent(Land with { OracleText = landText }, 2, game.Turn, true, false, 0);
                game.Seats[1].Player.Board.Add(land);
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Null(active.FirstCatalogComboAttemptTurn);
            Assert.Equal(wins, game.Seats.Where(seat => seat != active).All(seat => seat.Loss is not null));
            Assert.Equal(wins ? counters - 12 : counters, permanent.PowerCounters);
            if (wins)
            {
                Assert.Equal(counters > 12, active.Player.Board.Contains(permanent));
                Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(0, seat.Life));
            }
            else
            {
                active.Player.Board.Remove(permanent);
            }
        });

        Assert.Equal(wins, game.Winner == game.Seats[0]);
        Assert.Equal(wins, game.WonByWalkingBallista);
        if (wins)
        {
            Assert.Equal(TableLossCause.Drain, game.WinCause);
        }
    }

    /// <summary>The pilot can buy the last counters with spare mana after combat.</summary>
    [Theory]
    [InlineData(11, 3, false)]
    [InlineData(11, 4, true)]
    [InlineData(10, 8, true)]
    public void PlayOwnTurn_BallistaCanBuyLethalCounters_UsesFourManaPerCounter(int counters, int lands, bool wins)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Hand.Clear();
            int blankIndex = 0;
            while (player.Library[blankIndex] < 3)
            {
                blankIndex++;
            }

            player.SwapLibraryCards(blankIndex, player.Library.Length - 1);
            var ballista = new GoldfishPlayer.Permanent(Ballista, 1, game.Turn, false, false, counters)
            {
                BaseToughness = 0,
                PowerCounters = counters,
            };
            player.Board.Add(ballista);
            for (int land = 0; land < lands; land++)
            {
                player.Board.Add(new GoldfishPlayer.Permanent(Land, 2, 0, true, false, 0));
            }

            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            player.PlayOwnTurn();
            Assert.Equal(wins ? 0 : counters, ballista.PowerCounters);
            Assert.Equal(wins ? 0 : lands, player.Mana.Available);
        });

        Assert.Equal(wins, game.WonByWalkingBallista);
        if (wins)
        {
            Assert.Equal(TableLossCause.Drain, game.WinCause);
        }
    }

    [Theory]
    [InlineData(11, 22, 3)]
    [InlineData(12, 12, 4)]
    public void PlayOwnTurn_BallistaHasDamageButNoLegalFinish_PreservesMana(int counters, int expected, int mana)
    {
        var doubler = TableAnswerTestDecks.Body("Grower", 1, 0) with
        {
            Effects = [new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
                { ActivationCost = new Cost { Generic = 1 } }],
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, doubler, Land, Land, Land, Land]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Clear();
            player.Resolve(1, powerCounters: counters);
            player.Resolve(2, powerCounters: 1);
            for (int id = 3; id <= 6; id++)
            {
                player.EnterLand(id);
            }
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }
            game.Seats[1].Player.Board.Add(new GoldfishPlayer.Permanent(
                Land with { OracleText = "You have hexproof." }, 1, 0, true, false, 0));

            player.PlayOwnTurn();

            Assert.Equal(expected, player.Board.Single(p => p.Id == 1).PowerCounters);
            Assert.Equal(mana, player.Mana.Available);
            Assert.Null(game.Winner);
            Assert.False(game.WonByWalkingBallista);
        });
    }

    [Fact]
    public void CheckBoardCombo_SecondBallistaHasEnoughCounters_UsesThatCopy()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, Ballista]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            active.Player.Hand.Clear();
            active.Player.Resolve(1, powerCounters: 1);
            active.Player.Resolve(2, powerCounters: 13);
            foreach (var opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 4;
            }

            active.Player.Policy.CheckBoardCombo();

            Assert.True(game.WonByWalkingBallista);
            Assert.All(active.Player.Board, piece => Assert.Equal(1, piece.PowerCounters));
            Assert.Same(active, game.Winner);
        });
    }

    /// <summary>Creates a deterministic Ballista table with the supplied opponent interaction when applicable.</summary>
    private static TableGame CreateGame()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Ballista, Land]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
