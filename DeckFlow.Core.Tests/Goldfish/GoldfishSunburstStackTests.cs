using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies that a spell keeps its own payment throughout priority.</summary>
public sealed class GoldfishSunburstStackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_ReservedAnswerCanUseRemainingCharge_SpendsOnlyTheCommittedCounter(bool reserveWholeSource)
    {
        var decks = Create();
        decks[0] = Deck([Blank], [
            Blank with { Name = "Pentad Prism", IsPermanent = true, Types = CardType.Artifact },
            Blank with { Name = "Pool", IsPermanent = true, Types = CardType.Artifact, PermanentMana = new Mana(ManaColor.Blue, 2) },
        ]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        bool checkedReserve = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1, charge: 2);
            var prism = Assert.Single(player.Board);
            var answer = new Cost { Symbols = [new Symbol(ManaColor.Blue)] };
            Assert.False(player.Mana.Pay(new Cost { Generic = 2 }, reserve: answer));
            var cost = new Cost { Generic = 1 };
            if (reserveWholeSource)
            {
                // Paying blue from Pool first strands the rest of its mana at end of turn.
                // The fallback must reserve the whole Pool and only one counter.
                Assert.True(player.Hand.Remove(2));
                player.Resolve(2);
                player.Mana.Float(new Mana(GoldfishMana.AnyColor, 1));
                cost = new Cost { Symbols = [new Symbol(ManaColor.Blue), new Symbol(ManaColor.Green)] };
                answer = new Cost { Symbols = [new Symbol(ManaColor.Blue), new Symbol(ManaColor.Blue), new Symbol(ManaColor.Red)] };
            }
            Assert.True(player.Mana.Pay(cost, reserve: answer, spend: false));
            Assert.Equal(2, prism.Charge);
            Assert.True(player.Mana.Pay(cost, reserve: answer));
            Assert.Equal(1, prism.Charge);
            Assert.True(player.Mana.Pay(answer));
            Assert.Equal(0, prism.Charge);
            checkedReserve = true;
        });
        Assert.True(checkedReserve);
    }

    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 0)]
    public void Cast_SunburstEntersWithItsOwnPayment_IgnoresLaterPayments(bool stack, bool free, int expected)
    {
        var prism = Blank with
        {
            Name = "Pentad Prism",
            IsPermanent = true,
            Types = CardType.Artifact,
            CastingCost = new Cost { Generic = 2 },
        };
        var decks = Create();
        decks[0] = Deck([Blank], [prism]);
        GoldfishPlayer? pending = null;
        bool intervened = false;
        bool checkedEntry = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (seat != 0 || pending is null || intervened)
                {
                    return;
                }

                Assert.Empty(pending.Board);
                pending.Mana.Float(new Mana(ManaColor.Blue, 1));
                Assert.True(pending.Mana.Pay(new Cost { Generic = 1 }));
                Assert.Equal(1, pending.Mana.PaidColorCount);
                intervened = true;
            },
        };

        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack ? pilot : null);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            // Free casts must ignore even a previous payment containing two colors.
            player.Mana.Float(new Mana(ManaColor.White, 1));
            player.Mana.Float(new Mana(ManaColor.Red, 1));
            Assert.True(player.Mana.Pay(prism.CastingCost));
            Assert.Equal(2, player.Mana.PaidColorCount);
            pending = player;
            Assert.True(player.Cast(1, free: free));
            pending = null;
            Assert.Equal(stack, intervened);
            Assert.Equal(expected, Assert.Single(player.Board).Charge);
            checkedEntry = true;
        });
        Assert.True(checkedEntry);
    }
}
