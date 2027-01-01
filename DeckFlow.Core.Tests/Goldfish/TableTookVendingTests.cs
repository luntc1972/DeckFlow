using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Finite draw and payoff requirements for Peregrin Took and Vending Machine.</summary>
public sealed class TableTookVendingTests
{
    private static readonly GoldfishCard Took = Read("Peregrin Took", "Legendary Creature — Halfling Citizen",
        "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.\n"
        + "Sacrifice three Foods: Draw a card.", "{2}{G}");
    private static readonly GoldfishCard Vending = Read("Nuka-Cola Vending Machine", "Artifact",
        "{1}, {T}: Create a Food token.\nWhenever you sacrifice a Food, create a tapped Treasure token.", "{3}");
    private static readonly GoldfishCard Rosie = Read("Rosie Cotton of South Lane", "Legendary Creature — Halfling Peasant",
        "When Rosie Cotton enters, create a Food token.\nWhenever you create a token, put a +1/+1 counter on target creature you control other than Rosie Cotton.",
        "{2}{W}");
    private static readonly GoldfishCard Ballista = Read("Walking Ballista", "Artifact Creature — Construct",
        "This creature enters with X +1/+1 counters on it.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.", "{X}{X}");
    private static readonly GoldfishCard Altar = Read("Altar of the Brood", "Artifact",
        "Whenever another permanent you control enters, each opponent mills a card.", "{1}");
    private static readonly GoldfishCard Ulamog = Read("Ulamog, the Infinite Gyre", "Legendary Creature — Eldrazi",
        "When Ulamog is put into a graveyard from anywhere, its owner shuffles their graveyard into their library.", "{11}");

    [Theory]
    [InlineData("Altar of the Brood", true)]
    [InlineData("Grinding Stone", false)]
    public void TookVendingPayoffs_MillOnlyFromBoundRule_UsesActualSourceName(string name, bool disabled)
    {
        const string text = "Whenever another permanent you control enters, each opponent mills a card.";
        var rules = GoldfishMerchantTests.LocalRules(disabled
            ? """{"card":"Altar of the Brood","enabled":false}"""
            : """
              {"card":"Grinding Stone","note":"Mill on another permanent entering.",
               "abilities":[{"line":"Whenever another permanent you control enters, each opponent mills a card.",
               "requires":"artifact","when":"otherPermanentEnters","kind":"millOpponents"}]}
              """);
        var (_, cards) = GoldfishCardProfiler.ProfileCards(
            [new DeckFlow.Core.Manabase.DeckCardEntry { Card = Card(name, "Artifact", text, "{1}", 1), Quantity = 1 }], rules);
        var source = Assert.Single(cards);
        var combo = new GoldfishCombo([Took.Name, Vending.Name], GoldfishComboResult.CardDraw);
        var payoffs = TableGame.LoopPayoffs(GoldfishCardRules.Default.ComboPolicy.FindLoop(combo.CardNames)!, [Took, Vending, source, source]);
        if (disabled)
        {
            Assert.Empty(payoffs);
        }
        else
        {
            Assert.Equal(name, Assert.Single(payoffs));
        }
    }

    /// <summary>Two complete activations produce twelve Rosie triggers and require two legal draws.</summary>
    [Theory]
    [InlineData(3, 2, true, true, true)]
    [InlineData(3, 2, true, true, false)]
    [InlineData(3, 1, true, false, false)]
    [InlineData(2, 2, true, false, false)]
    [InlineData(3, 2, false, false, false)]
    [InlineData(3, 1, true, true, false, false, true)]
    [InlineData(3, 1, true, true, true, false, true)]
    [InlineData(3, 2, true, true, false, true)]
    [InlineData(3, 2, true, true, false, false)]
    [InlineData(3, 2, true, true, true, true)]
    [InlineData(3, 2, true, true, true, false)]
    public void CheckBoardCombo_TookVendingBallista_RequiresFoodRosieAndAllDraws(int food, int draws, bool hasRosie,
        bool wins, bool useStack, bool? secondFirst = null, bool sameName = false)
    {
        TableGame game = CreateGame(Ballista, pilot: useStack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = caster.Player;
            Add(player, Took, 1);
            Add(player, Vending, 2);
            var ballista = Add(player, Ballista, 3);
            ballista.PowerCounters = 1;
            ballista.Power = 1;
            if (secondFirst is bool first)
            {
                var other = Add(player, sameName ? Ballista : Ballista with { Name = "Second outlet" }, 5);
                other.PowerCounters = sameName ? 7 : 1;
                other.Power = other.PowerCounters;
                if (first)
                {
                    player.Board.Remove(other);
                    player.Board.Insert(0, other);
                }
            }
            AddTappedFoods(player, food);
            if (hasRosie)
            {
                Add(player, Rosie, 4);
            }

            player.MillFromTop(player.Library.Length - draws);
            foreach (var opponent in game.Seats.Where(seat => seat != caster))
            {
                opponent.Life = 4;
            }

            player.Policy.CheckBoardCombo();
            Assert.Equal(wins ? 1 : (int?)null, caster.FirstCatalogComboAttemptTurn);
            Assert.Null(caster.Loss);
            Assert.Equal(wins ? 0 : draws, player.Library.Length);
            Assert.Equal(1, ballista.PowerCounters);
            Assert.Null(player.PreferredCounterTarget);
            Assert.Equal(wins, game.Seats.Where(seat => seat != caster).All(seat => seat.Loss is not null));
            Assert.Equal(wins ? 3 * draws : 0, player.Board.Count(piece => piece.ResourceToken == GoldfishTokenType.Treasure && piece.Tapped));
            Assert.Equal(food, player.Board.Count(piece => piece.ResourceToken == GoldfishTokenType.Food && piece.Tapped));
        });

        Assert.Equal(wins, game.Winner == game.Seats[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TryReplay_AlternateNamesAndFoodCost_RequiresMatchingLiveRolesAndAccountsForEveryEntry(bool stack)
    {
        var baker = Took with
        {
            Name = "Baker",
            Effects = Took.Effects.Select(effect => effect.Kind == GoldfishCard.EffectKind.SacrificeFoodForDraw
                ? effect with { ActivationFoodCost = 2 } : effect).ToArray(),
        };
        var machine = Vending with { Name = "Machine" };
        var loop = new GoldfishComboPolicy.Loop([baker.Name, machine.Name],
            GoldfishCard.EffectKind.SacrificeFoodForDraw, false, 2);
        var game = CreateGame(Altar, pilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = caster.Player;
            Add(player, baker, 1);
            var wrong = Add(player, Vending, 2);
            Add(player, Altar, 3);
            player.MillFromTop(player.Library.Length - 2);
            AddTappedFoods(player, 2);
            var opponents = game.Seats.Where(seat => seat != caster).ToArray();
            foreach (var opponent in opponents)
            {
                opponent.Player.MillFromTop(opponent.Player.Library.Length - 8);
            }

            Assert.False(caster.TryReplay(loop, Altar.Name));
            Assert.Equal(2, player.Library.Length);
            player.RemoveFromBoard(wrong);
            Add(player, machine, 2);
            Assert.True(caster.TryReplay(loop, Altar.Name));
            Assert.Equal(0, player.Library.Length);
            Assert.Equal(4, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.All(opponents, opponent => Assert.Equal(0, opponent.Player.Library.Length));
        });
        Assert.True(ran);
    }

    /// <summary>Every successful draw produces six mill triggers and an empty library still requires a failed draw.</summary>
    [Theory]
    [InlineData(12, 2, false, true)]
    [InlineData(13, 2, false, false)]
    [InlineData(12, 2, true, false)]
    [InlineData(12, 2, false, true, true, false)]
    [InlineData(12, 2, false, true, true, true)]
    public void CheckBoardCombo_TookVendingAltar_HonorsMillBounds(int library, int draws, bool reshuffler, bool mills,
        bool rename = false, bool stack = false)
    {
        var millSource = rename ? Altar with { Name = "Second mill source" } : Altar;
        TableGame game = CreateGame(millSource, reshuffler, pilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = caster.Player;
            Add(player, Took, 1);
            Add(player, Vending, 2);
            Add(player, millSource, 3);
            player.MillFromTop(player.Library.Length - draws);
            AddTappedFoods(player, 3);
            var opponents = game.Seats.Where(seat => seat != caster).ToArray();
            foreach (var opponent in opponents)
            {
                opponent.Player.MillFromTop(opponent.Player.Library.Length - library);
            }

            if (reshuffler)
            {
                opponents[0].Player.PutOnTop(1);
            }

            int[] before = opponents.Select(seat => seat.Player.Library.Length).ToArray();
            player.Policy.CheckBoardCombo();
            Assert.Equal(mills ? new int[3] : before, opponents.Select(seat => seat.Player.Library.Length));
            Assert.Equal(mills ? 0 : draws, player.Library.Length);
            Assert.All(opponents, seat => Assert.Null(seat.Loss));
            if (mills)
            {
                opponents[0].Player.Draw(1);
                game.StackPilot?.FinishModelAction();
                Assert.Equal(TableLossCause.EmptyLibrary, opponents[0].Loss?.Cause);
            }
        });
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(3, 6)]
    public void CheckBoardCombo_AltarLeavesDuringVending_MillsOnlyObservedEntries(int triggersResolved, int milled)
    {
        GoldfishPlayer? player = null;
        GoldfishPlayer.Permanent? altar = null;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (player is not null && altar is { Removed: false }
                    && player.ResourceTokenCount(GoldfishTokenType.Food) == triggersResolved
                    && player.ResourceTokenCount(GoldfishTokenType.Treasure) == triggersResolved)
                {
                    player.Remove(altar);
                }
            },
        };
        var game = CreateGame(Altar, pilot: pilot);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            player = caster.Player;
            Add(player, Took, 1);
            Add(player, Vending, 2);
            AddTappedFoods(player, 3);
            altar = Add(player, Altar, 3);
            var opponents = game.Seats.Where(seat => seat != caster).ToArray();
            foreach (var opponent in opponents)
            {
                opponent.Player.MillFromTop(opponent.Player.Library.Length - 6);
            }
            int library = player.Library.Length;
            player.Policy.CheckBoardCombo();
            Assert.True(altar.Removed);
            Assert.Equal(library - 1, player.Library.Length);
            Assert.All(opponents, seat => Assert.Equal(6 - milled, seat.Player.Library.Length));
            if (milled == 6)
            {
                Assert.All(opponents, seat => Assert.Equal(caster.Position, seat.Player.MillComboSource));
            }
        });
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    /// <summary>The initial removal window can stop the line before any Food or library cards are spent.</summary>
    [Fact]
    public void CheckBoardCombo_TookVendingAltar_RemovalStopsActivation()
    {
        GoldfishCard answer = Read("Opponent answer", "Instant", "Destroy target artifact.", "{1}");
        TableGame game = CreateGame(Altar, answer: answer);
        game.Run(default, caster =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = caster.Player;
            Add(player, Took, 1);
            Add(player, Vending, 2);
            Add(player, Altar, 3);
            player.MillFromTop(player.Library.Length - 2);
            AddTappedFoods(player, 3);

            var opponents = game.Seats.Where(seat => seat != caster).ToArray();
            foreach (var opponent in opponents)
            {
                opponent.Player.MillFromTop(opponent.Player.Library.Length - 12);
            }

            GoldfishPlayer defender = opponents[0].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.EnterLand(2, false);
            player.Policy.CheckBoardCombo();

            Assert.Equal(1, caster.CombosStopped);
            Assert.Empty(defender.Hand);
            Assert.Equal(2, player.Library.Length);
            Assert.All(opponents, seat => Assert.Equal(12, seat.Player.Library.Length));
            Assert.Equal(3, player.Board.Count(piece => piece.ResourceToken == GoldfishTokenType.Food && piece.Tapped));
        });
    }

    /// <summary>Seeds exactly the requested number of tapped Foods with Took's replacement active.</summary>
    private static void AddTappedFoods(GoldfishPlayer player, int count)
    {
        player.MakeTokens(GoldfishTokenType.Food, count - 1, tapped: true);
    }

    /// <summary>Creates a deterministic Took and Vending table with the chosen payoff and optional disruption.</summary>
    private static TableGame CreateGame(GoldfishCard payoff, bool reshuffler = false, GoldfishCard? answer = null,
        GoldfishStackPilot? pilot = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Took, Vending, payoff, Rosie],
            new GoldfishCombo([Took.Name, Vending.Name], GoldfishComboResult.CardDraw));
        if (reshuffler)
        {
            decks[1] = Deck([Blank], [Ulamog]);
        }
        else if (answer is not null)
        {
            decks[1] = Deck([Blank], [answer, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
    }

    /// <summary>Places a fixture creature or artifact on the selected battlefield.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int id)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, player.Driver.Turn, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }

    /// <summary>Profiles the printed combo piece or payoff used in the Took and Vending fixture.</summary>
    private static GoldfishCard Read(string name, string type, string oracle, string mana) =>
        Profile(Card(name, type, oracle, mana, 3)).Library.Single(card => card.Name == name);
}
