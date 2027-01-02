using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Real discard events and their per-card or per-batch triggers.</summary>
public sealed class TableDiscardTests
{
    private static readonly GoldfishCard Feast = Read("Feast of Sanity", "Enchantment",
        "Whenever you discard a card, this enchantment deals 1 damage to any target and you gain 1 life.", "{3}{B}");
    private static readonly GoldfishCard Confessor = Read("Confessor", "Creature",
        "Whenever a player discards a card, you may gain 1 life.", "{W}");
    private static readonly GoldfishCard Tinybones = Read("Tinybones, Pocket Nuisance", "Legendary Creature",
        "When Tinybones enters, each opponent discards a card.\nWhenever a player discards one or more cards, Tinybones deals 1 damage to each opponent.", "{B}");
    private static readonly GoldfishCard Cycling = Read("Cycling fixture", "Creature", "Cycling {1}", "{7}");

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(true, false, true)]
    public void Cleanup_DiscardGainsLife_DeclinesPaidReplacementOnlyForFullActiveHand(bool stack, bool rival, bool shuffle = false)
    {
        var listener = Read("Niv-Mizzet, Ghost Counsel", "Legendary Creature — Dragon Spirit",
            "Whenever you gain life, you may pay that much life. If you do, draw that many cards.\n" +
            "{T}: Each opponent loses 1 life and you gain 1 life.", "{3}{W}{B}");
        var decks = TableTestDecks.Create();
        int owner = rival ? 1 : 0;
        var filler = Blank with { IsModelled = true };
        var giant = Read("Ulamog, the Infinite Gyre", "Legendary Creature — Eldrazi", GoldfishGraveyardShuffleTests.Printed, "{11}");
        decks[owner] = Deck([Blank], [Confessor, listener, shuffle ? giant : filler, .. Enumerable.Repeat(filler, 8)]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, TriggerLimit = 12 } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        int before = 0;
        bool checkedCleanup = false;
        game.Run(default, active =>
        {
            var seat = game.Seats[owner];
            var p = seat.Player;
            if (game.Turn == 1)
            {
                Assert.True(p.Hand.Remove(1));
                Assert.True(p.Hand.Remove(2));
                Add(p, Confessor, 1);
                Add(p, listener, 2);
                p.Draw(2);
                active.Player.Draw(1);
                before = p.Library.Length;
            }
            if (game.Turn == 2)
            {
                Assert.Equal(rival ? 40 : 41, seat.Life);
                Assert.Equal(before + (shuffle ? 1 : 0) - (rival ? 1 : 0), p.Library.Length);
                if (shuffle)
                {
                    Assert.Contains(3, p.Library.ToArray());
                }
                Assert.Equal(7, game.Seats[0].Player.Hand.Count);
                checkedCleanup = true;
            }
        });
        Assert.True(checkedCleanup, pilot?.StopReason);
    }

    /// <summary>Cleanup discards two cards together but per-card triggers still resolve twice.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscardToHandSize_TwoCards_PerCardAndBatchListenersDiffer(bool ownerDiscards)
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SetListeners(active.Player);
            var discarder = ownerDiscards ? active : game.Seats[1];
            discarder.Player.Draw(2);
            discarder.Player.DiscardToHandSize();

            Assert.Equal(7, discarder.Player.Hand.Count);
            Assert.Equal(ownerDiscards ? 44 : 42, active.Life);
            Assert.Equal(ownerDiscards ? 115 : 117, game.Seats.Where(seat => seat != active).Sum(seat => seat.Life));
        });
    }

    /// <summary>Both Feast triggers choose targets before either damage event happens.</summary>
    [Fact]
    public void DiscardToHandSize_FeastTargetLeaves_SecondTriggerLosesItsTarget()
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(active.Player, Feast, 1);
            var target = game.Seats[1];
            target.Life = 1;
            GoldfishEffects.CreateToken(target.Player, 10);
            active.Player.Draw(2);
            active.Player.DiscardToHandSize();

            Assert.NotNull(target.Loss);
            Assert.Equal(41, active.Life);
            Assert.Equal(40, game.Seats[2].Life);
            Assert.Equal(40, game.Seats[3].Life);
        });
    }

    /// <summary>Only opponents who actually discard generate a batch for Tinybones.</summary>
    [Fact]
    public void Resolve_TinybonesEnters_DiscardEachOpponentWithCards()
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Add(active.Player, Confessor, 2);
            game.Seats[1].Player.Hand.Clear();
            active.Player.Resolve(3);

            Assert.Empty(game.Seats[1].Player.Hand);
            Assert.Equal(6, game.Seats[2].Player.Hand.Count);
            Assert.Equal(6, game.Seats[3].Player.Hand.Count);
            Assert.Equal(42, active.Life);
            Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(38, seat.Life));
        });
    }

    /// <summary>Blood and cycling discard before their own draw and notify the same listeners.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_BloodOrCycling_FiresNativeDiscardTriggers(bool cycle)
    {
        TableGame game = Game();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = active.Player;
            SetListeners(player);
            player.Hand.Clear();
            player.Hand.Add(cycle ? 4 : 5);
            player.Mana.Float(new Mana(ManaColor.Colorless, 2));
            if (cycle)
            {
                player.Policy.Cycle(usedLandDrop: false);
            }
            else
            {
                player.MakeTokens(GoldfishTokenType.Blood, 1);
                player.UseTokens(GoldfishTokenType.Blood);
            }

            Assert.Single(player.Hand);
            Assert.DoesNotContain(cycle ? 4 : 5, player.Hand);
            Assert.Equal(42, active.Life);
            Assert.Equal(116, game.Seats.Where(seat => seat != active).Sum(seat => seat.Life));
        });
    }

    /// <summary>Milling and London mulligan bottoming never count as a discard.</summary>
    [Fact]
    public void MillOrBottomCards_DoesNotFireDiscardTriggers()
    {
        TableGame game = Game(keepOpening: false);
        var active = game.Seats[0];
        var player = active.Player;
        SetListeners(player);
        player.Open();
        Assert.True(player.MulliganBottomCount > 0);
        player.MillFromTop(2);
        int returned = player.Hand[0];
        player.Hand.RemoveAt(0);
        player.PutOnTop(returned);
        Assert.Equal(returned, player.TopCard);
        Assert.Equal(40, active.Life);
        Assert.All(game.Seats, seat => Assert.Equal(40, seat.Life));
    }

    /// <summary>Creates a scripted table for discard and opposing discard-trigger measurements.</summary>
    private static TableGame Game(bool keepOpening = true)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Feast, Confessor, Tinybones, Cycling, Blank]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = keepOpening });
    }

    /// <summary>Installs the requested discard listeners before the fixture action.</summary>
    private static void SetListeners(GoldfishPlayer player)
    {
        Add(player, Feast, 1);
        Add(player, Confessor, 2);
        Add(player, Tinybones, 3);
    }

    /// <summary>Adds a permanent to a controlled discard fixture board.</summary>
    private static void Add(GoldfishPlayer player, GoldfishCard card, int id) =>
        player.Board.Add(new GoldfishPlayer.Permanent(card, id, player.Driver.Turn, false, false, card.Power));

    /// <summary>Profiles the printed spell or permanent used to produce the discard observation.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost) =>
        Assert.Single(Profile(Card(name, type, text, cost, 4)).Library, card => card.Name == name);
}
