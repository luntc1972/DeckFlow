using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSoloStackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SyntheticCounter_OnlyRealSpellsPublishCastEvents(bool defend)
    {
        var listener = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.SpellCast, 1)],
        };
        var payoff = Spell("Payoff", 7) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 5)],
        };
        var protection = Counter("Protection", "Counter target spell.");
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell, GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
        };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([Blank], [listener, payoff, defend ? protection : Blank]),
            PodProfile.ForBracket(3), 1, 0, stats, script, useStack: true);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(listener, 1, -1, false, false, 0));

        Assert.Equal(defend, player.Cast(2, free: true));
        Assert.Equal(defend ? 2 : 1, player.SpellsCastThisTurn);
        Assert.Equal(defend ? 0 : 1, stats.Counters);
        Assert.Equal(defend ? 47 : 41, game.Life);
        Assert.Equal(1, game.SyntheticCounterAttempts);
        Assert.DoesNotContain(2, player.Hand);
        Assert.True(game.Rivals[0].Use(GoldfishRival.Answer.Counterspell, 1));
    }

    [Theory]
    [InlineData("Permission", "Counter target spell.", true)]
    [InlineData("Veto", "Counter target noncreature spell.", true)]
    [InlineData("Instant", "Counter target instant spell.", true)]
    [InlineData("Bilbo's Gambit", "Return target spell to its owner's hand.", true)]
    [InlineData("Summons", "Counter target creature spell.", false)]
    [InlineData("Limit", "Counter target spell with mana value 2 or less.", false)]
    [InlineData("Reverse the Polarity", "Choose one —\n• Counter all other spells.", false)]
    [InlineData("No reading", "", false)]
    [InlineData("Unknown", "Counter target spell if it is red.", false)]
    public void Cast_SyntheticCounter_RequiresKnownLegalDefense(string name, string text, bool defend)
    {
        var game = CounterGame(true, Counter(name, text));
        var player = game.Player!;
        Assert.Equal(defend, player.Cast(1, free: true));
        Assert.Equal(!defend, player.Hand.Contains(2));
        Assert.Equal(defend ? 2 : 1, player.SpellsCastThisTurn);
        Assert.Equal(1, game.SyntheticCounterAttempts);
        Assert.Equal(defend ? 39 : 40, game.Life);
    }

    [Fact]
    public void Cast_SyntheticCounter_SkipsIllegalFirstOptionAndUsesLegalAnswer()
    {
        var game = CounterGame(true, Counter("First", "Counter target creature spell."),
            Counter("Second", "Counter target spell."));
        var player = game.Player!;
        Assert.True(player.Cast(1, free: true));
        Assert.Contains(2, player.Hand);
        Assert.DoesNotContain(3, player.Hand);
    }

    [Fact]
    public void Cast_LegacyCounter_KeepsAbstractAnswerBehavior()
    {
        var game = CounterGame(false, Counter("Sparse", ""));
        Assert.True(game.Player!.Cast(1, free: true));
        Assert.DoesNotContain(2, game.Player.Hand);
        Assert.Equal(0, game.SyntheticCounterAttempts);
    }

    [Theory]
    [InlineData(3, false, false, 3)]
    [InlineData(4, false, true, 1)]
    [InlineData(3, true, true, 2)]
    public void Cast_CounterPayment_ReservesPendingLifeLoss(int life, bool mana, bool defend, int remaining)
    {
        var grant = Spell("Grant", 0) with
        {
            Effects = [new Effect(EffectKind.LifeForMana, Trigger.Continuous, 2) { LifePaymentColor = ManaColor.Black }],
        };
        var answer = Counter("Answer", "Counter target spell.") with { CastingCost = GoldfishCostParser.Parse("{B}") };
        var game = CounterGame(true, answer, grant);
        var player = game.Player!;
        game.Life = life;
        Assert.True(player.Hand.Remove(3));
        player.Board.Add(new GoldfishPlayer.Permanent(grant, 3, -1, false, false, 0));
        if (mana)
        {
            player.Mana.Float(new Mana(ManaColor.Black, 1));
        }

        Assert.Equal(defend, player.Cast(1, free: true));
        Assert.Equal(!defend, player.Hand.Contains(2));
        Assert.Equal(remaining, game.Life);
        Assert.False(game.Finished);
    }

    private static GoldfishCard Counter(string name, string text) => Spell(name, 0) with
    {
        Types = CardType.Instant,
        Answers = Answer.Counterspell,
        OracleText = text,
    };

    private static GoldfishGame CounterGame(bool stack, params GoldfishCard[] answers)
    {
        var payoff = Spell("Payoff", 7) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 1)],
        };
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
        };
        var game = new GoldfishGame(Deck([Blank], [payoff, .. answers]), PodProfile.ForBracket(3), 1, 0, null,
            script, useStack: stack);
        game.Player!.Open();
        return game;
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void Cast_OptionalDraw_ReservesLifeForSpellBelowTrigger(int life, int drawn)
    {
        var listener = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.SpellCast, 1) { OptionalDraw = true, DrawLifeLoss = 1 }],
        };
        var spell = Spell("Payoff", 0) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 1)],
        };
        var game = new GoldfishGame(Deck([Blank], [listener, spell]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        game.Life = life;
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(listener, 1, -1, false, false, 0));
        int before = player.Hand.Count;
        Assert.True(player.Cast(2));
        Assert.Equal(before - 1 + drawn, player.Hand.Count);
        Assert.Equal(1, game.Life);
        Assert.False(game.Finished);
    }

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
