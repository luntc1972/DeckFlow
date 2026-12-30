using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Payment timing at the boundary between a cast and the table's answer policy.</summary>
public sealed class GoldfishOpponentPaymentTests
{
    /// <summary>The caster protects an answer even when an observer could take the last untapped Island.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void Cast_HeldCounterspell_PaysOnlyFromSpareMana(int islands, int draws)
    {
        var (observer, caster) = PrepareTable();
        caster.OwnTurns = 4;
        for (int id = 3; id < 3 + islands; id++)
        {
            caster.Player.Hand.Remove(id);
            caster.Player.EnterLand(id, forceTapped: false);
        }
        Assert.NotNull(caster.Player.Policy.TableReserve());
        int before = observer.Hand.Count;

        Assert.True(caster.Player.Cast(1));

        Assert.Equal(before + draws, observer.Hand.Count);
        Assert.NotNull(caster.Player.Policy.TableReserve());
        Assert.Single(caster.Player.Board, p => p.Land && !p.Tapped);
    }

    /// <summary>A later loss does not undo an unpaid trigger that already resolved.</summary>
    [Fact]
    public void Cast_PayerEliminatedLater_KeepsEarnedDraw()
    {
        var (observer, caster) = PrepareTable();
        int before = observer.Hand.Count;
        using (caster.Player.Driver.DeferCastTriggers())
        {
            Assert.True(caster.Player.Cast(1));
            Assert.Equal(before + 1, observer.Hand.Count);
            caster.Game.ApplyLifeBatch([new(caster.Position, -40, caster.Position, TableLossCause.OwnLifePayment)]);
            Assert.NotNull(caster.Loss);
        }

        Assert.Equal(before + 1, observer.Hand.Count);
    }

    /// <summary>The first offer cannot consume the mana committed to the second combo spell.</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void ResolveComboPieces_SecondSpellNeedsOneMana_OnlySurplusCanPay(int mana, int draws)
    {
        var (observer, caster) = PrepareTable(Spell("Second", 1));
        caster.Player.Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Green, mana));
        int before = observer.Hand.Count;

        Assert.True(caster.Player.Driver.ResolveComboPieces([1, 2], null, []));

        Assert.Equal(2, caster.Player.SpellsCastThisTurn);
        Assert.Equal(before + draws, observer.Hand.Count);
        Assert.Equal(0, caster.Player.Mana.Available);
    }

    /// <summary>Earlier deferred triggers retain their budget through promotion into the ready queue.</summary>
    [Fact]
    public void DeferCastTriggers_LastUnitReserved_RejectsImmediateReaction()
    {
        var (observer, _) = PrepareTable();
        var listener = TableTestDecks.Creature("Listener", 1, new GoldfishCard.Effect(
            GoldfishCard.EffectKind.Draw, GoldfishCard.Trigger.OpponentCastsSpell, 1));
        var source = new GoldfishPlayer.Permanent(listener, 1, 0, false, false, 1);
        var queue = new GoldfishTriggerQueue(shared: true);
        int before = observer.Hand.Count;
        for (int i = 1; i < GoldfishTriggerQueue.Limit; i++)
        {
            Assert.True(queue.TryReserveImmediateReaction());
        }

        using (queue.DeferCastTriggers())
        {
            queue.Enqueue(observer, source, 0, null, 1, casterPosition: 0);
            Assert.False(queue.TryReserveImmediateReaction());
            Assert.Equal(before, observer.Hand.Count);
        }

        Assert.Equal(before + 1, observer.Hand.Count);
        Assert.False(queue.HasRoom);
    }

    private static (GoldfishPlayer Observer, TableGame.Seat Caster) PrepareTable(GoldfishCard? second = null)
    {
        var study = Profile(Card("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3)).Library[0];
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Spell("Test", 0), second ?? Interaction("Counter target spell."), Island, Island]);
        decks[2] = Deck([Blank], [study]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var observer = game.Seats[2].Player;
        observer.Open();
        observer.Hand.Remove(1);
        observer.Resolve(1);
        game.Seats[0].Player.Open();
        return (observer, game.Seats[0]);
    }
}
