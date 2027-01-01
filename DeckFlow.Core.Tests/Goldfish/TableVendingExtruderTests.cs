using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Food-seeded Vending, Manufactor and Extruder lines with live table payoffs.</summary>
public sealed class TableVendingExtruderTests
{
    private static readonly GoldfishCard Vending = TestCard("Nuka-Cola Vending Machine", "Artifact",
        "{1}, {T}: Create a Food token.\nWhenever you sacrifice a Food, create a tapped Treasure token.", "{3}", 3);
    private static readonly GoldfishCard Manufactor = TestCard("Academy Manufactor", "Artifact Creature — Assembly-Worker",
        "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3) with
    {
        Power = 1,
        Toughness = 3,
    };
    private static readonly GoldfishCard Extruder = TestCard("Extruder", "Artifact Creature — Juggernaut",
        "Echo {4}\nSacrifice an artifact: Put a +1/+1 counter on target creature.", "{4}", 4) with
    {
        Power = 4,
        Toughness = 3,
    };
    private static readonly GoldfishCard Altar = TestCard("Altar of the Brood", "Artifact",
        "Whenever another permanent you control enters, each opponent mills a card.", "{1}", 1);
    private static readonly GoldfishCard Ballista = TestCard("Walking Ballista", "Artifact Creature — Construct",
        "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
        "{X}{X}", 0) with
    {
        Power = 0,
        Toughness = 0,
    };

    [Fact]
    public void AddTableAttempts_ReplacementHasAdditionalUnmodeledRestriction_RejectsReplay()
    {
        var combo = new GoldfishCombo([Vending.Name, Manufactor.Name, Extruder.Name], GoldfishComboResult.Win);
        var restricted = TestCard(Manufactor.Name, "Artifact Creature — Assembly-Worker",
            Manufactor.OracleText + "\nPlayers can't sacrifice artifacts.", "{3}", 3);
        Assert.Contains(restricted.Effects, effect => effect.Replacement is not null);
        Assert.Empty(GoldfishCombos.AddTableAttempts([], [Vending, restricted, Extruder, Ballista], [combo]));
    }

    [Fact]
    public void AddTableAttempts_MultipleCounterDamageSources_TriesEachDistinctPayoff()
    {
        var combo = new GoldfishCombo([Vending.Name, Manufactor.Name, Extruder.Name], GoldfishComboResult.Win);
        var archer = Ballista with { Name = "Counter Archer" };
        GoldfishCard[] cards = [Vending, Manufactor, Extruder, Ballista, archer, archer];

        var attempts = GoldfishCombos.AddTableAttempts([], cards, [combo]);

        Assert.Equal([Ballista.Name, archer.Name], attempts.Select(attempt => attempt.Payoff!).ToArray());
        Assert.All(attempts, attempt => Assert.Equal(attempt.Payoff, attempt.CardNames[^1]));
    }

    /// <summary>Checks that the catalog's win classification still requires an available supported table payoff.</summary>
    [Fact]
    public void BuildAttempts_VendingExtruderCatalogWin_RequiresProvedTablePayoff()
    {
        var combo = new GoldfishCombo([Vending.Name, Manufactor.Name, Extruder.Name], GoldfishComboResult.Win);
        GoldfishCard[] cards = [Vending, Manufactor, Extruder, Ballista];

        Assert.Empty(GoldfishCombos.BuildAttempts(cards, [combo]));
        Assert.Empty(GoldfishCombos.AddTableAttempts([], [Vending, Manufactor, Extruder], [combo]));
        GoldfishCombos.Attempt attempt = Assert.Single(GoldfishCombos.AddTableAttempts([], cards, [combo]));
        Assert.Equal(GoldfishCard.EffectKind.SacrificeArtifactForCounter, attempt.Replay?.Activate);
        Assert.Equal("Walking Ballista", attempt.Payoff);

        var policy = new GoldfishComboPolicy([combo.CardNames.ToArray()]);
        var individual = GoldfishCombos.BuildAttempts(cards, [combo], policy);
        Assert.True(Assert.Single(GoldfishCombos.AddTableAttempts(individual, cards, [combo], policy)).ResolveIndividually);
    }

    /// <summary>Verifies that the Ballista line requires seed Food, a live payoff, and an available Extruder.</summary>
    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void CheckBoardCombo_VendingBallista_RequiresSeedLivePayoffAndExtruderBeforeEcho(bool seed, bool freshExtruder,
        bool liveBallista, bool wins)
    {
        TableGame game = Setup(Ballista);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SeedBoard(active.Player, seed, freshExtruder);
            if (liveBallista)
            {
                active.Player.Resolve(4, powerCounters: 1);
            }

            foreach (TableGame.Seat opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 2;
            }

            active.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins ? 1 : (int?)null, active.FirstCatalogComboAttemptTurn);

            Assert.Equal(wins, game.Seats.Where(seat => seat != active).All(seat => seat.Loss is not null));
            Assert.Equal(seed ? 1 : 0, active.Player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(wins ? 5 : 0, active.Player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(wins ? 5 : 0, active.Player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(0, active.Player.Mana.Treasure);
            Assert.All(active.Player.Board.Where(piece => piece.ResourceToken is not null), piece => Assert.True(piece.Tapped));
        });

        Assert.Equal(wins, game.Winner == game.Seats[0]);
    }

    /// <summary>Checks that the Altar line leaves opponents alive until a draw and declines unresolved reshuffles.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, true, true)]
    public void CheckBoardCombo_VendingAltar_WaitsForActualDrawAndRejectsReshuffle(bool reshuffler, bool useStack, bool rename = false)
    {
        GoldfishCard[] other = reshuffler ? Enumerable.Repeat(TestCard("Ulamog", "Creature",
            "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.", "{11}", 11), 10).ToArray() : [];
        var pilot = useStack ? new GoldfishStackPilot { UseCardModels = true } : null;
        TableGame game = Setup(rename ? Altar with { Name = "Mill Stone" } : Altar, other, pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Permanent extruder = SeedBoard(active.Player, seed: true, freshExtruder: true);
            active.Player.Resolve(4);
            TableGame.Seat[] opponents = game.Seats.Where(seat => seat != active).ToArray();
            int[] remaining = opponents.Select(seat => seat.Player.Library.Length).ToArray();
            active.Player.Policy.CheckBoardCombo();

            Assert.Null(game.Winner);
            Assert.All(opponents, seat => Assert.Null(seat.Loss));
            Assert.Equal(reshuffler ? remaining : new int[3], opponents.Select(seat => seat.Player.Library.Length));
            int iterations = reshuffler ? 0 : (remaining.Max() + 2) / 3;
            Assert.Equal(iterations, extruder.PowerCounters);
            Assert.Equal(iterations, active.Player.ResourceTokenCount(GoldfishTokenType.Treasure));
            if (!reshuffler)
            {
                opponents[0].Player.Draw(1);
                pilot?.FinishModelAction();
                Assert.Equal(TableLossCause.EmptyLibrary, opponents[0].Loss?.Cause);
            }
        });
    }

    /// <summary>Verifies that a legal removal response can stop the line before any Food is sacrificed.</summary>
    [Fact]
    public void CheckBoardCombo_VendingBallista_GivesRemovalAResponseBeforeTheFirstSacrifice()
    {
        GoldfishCard answer = TestCard("Opponent answer", "Instant", "Destroy target artifact.", "{1}", 1);
        TableGame game = Setup(Ballista, [answer, Land]);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SeedBoard(active.Player, seed: true, freshExtruder: true);
            active.Player.Resolve(4, powerCounters: 1);
            foreach (TableGame.Seat opponent in game.Seats.Where(seat => seat != active))
            {
                opponent.Life = 2;
            }

            GoldfishPlayer defender = game.Seats[1].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.EnterLand(2);
            active.Player.Policy.CheckBoardCombo();

            Assert.Equal(1, active.CombosStopped);
            Assert.Equal(1, active.FirstCatalogComboAttemptTurn);
            Assert.Empty(defender.Hand);
            Assert.Equal(1, active.Player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(0, active.Player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Null(seat.Loss));
        });
    }

    [Fact]
    public void CheckBoardCombo_ProfiledStack_RecordsVendingAttemptAndResolvesPaidLoop()
    {
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = Setup(Ballista, pilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SeedBoard(active.Player, seed: true, freshExtruder: true);
            active.Player.Resolve(4, powerCounters: 1);
            foreach (var opponent in game.Seats.Where(other => other != active))
            {
                opponent.Life = 2;
            }
            active.Player.Policy.CheckBoardCombo();
            Assert.Equal(1, active.FirstCatalogComboAttemptTurn);
        });

        Assert.Same(game.Seats[0], game.Winner);
        Assert.True(game.WonByCounterDamage);
        Assert.Equal(TableLossCause.Combo, game.WinCause);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
        Assert.Null(pilot.StopReason);
    }

    /// <summary>Installs Vending, Manufactor, Extruder, and the requested seed Food for a controlled attempt.</summary>
    private static Permanent SeedBoard(GoldfishPlayer player, bool seed, bool freshExtruder)
    {
        player.Resolve(1);
        if (seed)
        {
            player.MakeTokens(GoldfishTokenType.Food, 1, tapped: true);
        }

        player.Resolve(2);
        if (freshExtruder)
        {
            player.Resolve(3, entersTapped: true);
        }
        else
        {
            player.Board.Add(new Permanent(Extruder, 3, 0, false, true, Extruder.Power));
        }

        return player.Board.Single(piece => piece.Id == 3);
    }

    /// <summary>Creates the combo table with the selected payoff and opposing fixture cards.</summary>
    private static TableGame Setup(GoldfishCard payoff, GoldfishCard[]? other = null, GoldfishStackPilot? pilot = null)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Vending, Manufactor, Extruder, payoff],
            new GoldfishCombo([Vending.Name, Manufactor.Name, Extruder.Name], GoldfishComboResult.None));
        if (other is { Length: > 0 })
        {
            decks[1] = Deck([Blank], other);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
    }

    /// <summary>Builds a generic table fixture card with the requested characteristics.</summary>
    private static GoldfishCard TestCard(string name, string type, string text, string cost, int manaValue) =>
        Profile(Card(name, type, text, cost, manaValue)).Library.Single(card => card.Name == name);
}
