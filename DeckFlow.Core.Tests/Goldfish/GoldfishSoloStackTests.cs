using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSoloStackTests
{
    [Fact]
    public void EventBudget_FirstExcessEvent_StopsEvenWithoutListeners()
    {
        var game = Solo(Spell("Blank", 0));
        var player = game.Player!;
        player.Fire(Trigger.CardDrawn, GoldfishTriggerQueue.Limit);
        Assert.False(game.Finished);
        player.Fire(Trigger.CardDrawn);
        Assert.Equal("Trigger limit", game.StackStopReason);
        Assert.True(game.Finished);
    }

    [Fact]
    public void LifeGain_RepeatingMandatoryListener_StopsAtBudgetInsteadOfDroppingTrigger()
    {
        var game = Solo(Spell("Repeater", 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.LifeGained, 1)],
        });
        game.Player!.Fire(Trigger.LifeGained);
        Assert.Equal("Trigger limit", game.StackStopReason);
        Assert.Equal(40 + GoldfishTriggerQueue.Limit, game.Life);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void EndStep_OptionalDraw_ReservesLifeForPendingLoss(int life, int drawn)
    {
        var card = Spell("Observer", 0) with
        {
            Effects = [
                new Effect(EffectKind.Draw, Trigger.EndStep, 1) { OptionalDraw = true, DrawLifeLoss = 1 },
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 1)],
        };
        var game = Solo(card);
        var player = game.Player!;
        game.Life = life;
        int before = player.Hand.Count;
        player.Fire(Trigger.EndStep);
        Assert.Equal(before + drawn, player.Hand.Count);
        Assert.Equal(1, game.Life);
        Assert.False(game.Finished);
    }

    [Fact]
    public void EndStep_FrameLimit_ReportsIncompleteGameWithoutDeclaringWinner()
    {
        var card = Spell("Observer", 0) with
        {
            Effects = Enumerable.Repeat(new Effect(EffectKind.LifeGain, Trigger.EndStep, 1), 5).ToArray(),
        };
        var game = Solo(card);
        game.Player!.Fire(Trigger.EndStep, GoldfishTriggerQueue.Limit);
        Assert.Equal("Frame limit", game.StackStopReason);
        Assert.True(game.Finished);
        Assert.Equal(default, game.Result);
        Assert.Equal(40, game.Life);
    }

    private static GoldfishGame Solo(GoldfishCard card)
    {
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.BeginTriggerTurn();
        return game;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EventBudget_EmptyEventsAndTwoListeners_ChargesOnceAndResetsNextTurn(bool stack)
    {
        var card = Spell("Observer", 0) with
        {
            Effects = [
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 1),
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 2),
                new Effect(EffectKind.LifeLoss, Trigger.LifeGained, 1)],
        };
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: stack);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.BeginTriggerTurn();
        for (int i = 1; i < GoldfishTriggerQueue.Limit; i++)
        {
            player.QueueTrigger(Trigger.CardDrawn);
        }
        player.Fire(Trigger.EndStep);
        Assert.False(game.Finished);
        Assert.Equal(37, game.Life);

        player.BeginTriggerTurn();
        player.Fire(Trigger.EndStep);
        Assert.Equal(34, game.Life);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void EndStep_LifeGainTriggersLethalLoss_OnlyStackResolvesBeforeNextGain(bool stack, bool lethal)
    {
        var card = Spell("Listener", 0) with
        {
            Effects = [
                new Effect(EffectKind.LifeGain, Trigger.EndStep, 1),
                new Effect(EffectKind.LifeGain, Trigger.EndStep, 5),
                new Effect(EffectKind.LifeLoss, Trigger.LifeGained, 2)],
        };
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: stack);
        game.Life = 1;
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.Fire(Trigger.EndStep);

        Assert.Equal(lethal, game.Finished);
        Assert.Equal(lethal ? 0 : 3, game.Life);
    }
}
