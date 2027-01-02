using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLifeDrawPaymentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LifePayment_MandatoryDrawListenerWithAttachedLoss_Declines(bool stack)
    {
        var data = Card("Draw listener", "Creature", "Whenever you draw a card, you draw a card and you lose 2 life.", "{B}", 1)
            with
        { Power = "1", Toughness = "1" };
        var listener = Profile(data).Library[0];
        Assert.Equal(2, Assert.Single(listener.Effects).DrawLifeLoss);
        Run(stack, listener, null, (seat, player) =>
        {
            seat.Life = 2;
            int before = player.Hand.Count;
            player.GainLife(1);
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Equal(3, seat.Life);
            Assert.Equal(before, player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false, 0, 5, false)]
    [InlineData(true, 0, 5, false)]
    [InlineData(false, 0, 6, true)]
    [InlineData(true, 0, 6, true)]
    [InlineData(false, 2, 5, true)]
    [InlineData(true, 2, 5, true)]
    public void LifePayment_OwnAndOpposingLosses_ChargesOnlyFutureSecondDraw(bool stack, int prior, int life, bool pays)
    {
        var listener = TableTestDecks.Creature("Own listener", 1, new Effect(EffectKind.LifeLoss, Trigger.CardDrawn, 1),
            new Effect(EffectKind.LifeLoss, Trigger.SecondCardDrawn, 1));
        var rival = TableTestDecks.Creature("Other listener", 1, new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, 1));
        Run(stack, listener, rival, (seat, player) =>
        {
            seat.Life = life;
            int before = player.Hand.Count;
            player.GainLife(2);
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Equal(pays ? 1 : life + 2, seat.Life);
            Assert.Equal(before + (pays ? 2 : 0), player.Hand.Count);
        }, prior: prior);
    }

    [Theory]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    public void LifePayment_SecondDrawWithFee_ReservesBothCardsAndPaysFeeOnce(bool stack, int remaining, bool pays)
    {
        var listener = TableTestDecks.Creature("Once", 1, new Effect(EffectKind.Draw, Trigger.SecondCardDrawn, 2) { DrawLifeLoss = 1 });
        Run(stack, listener, null, (seat, player) =>
        {
            player.MillFromTop(player.Library.Length - remaining);
            seat.Life = 2;
            int before = player.Hand.Count;
            player.GainLife(2);
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Equal(pays ? 1 : 4, seat.Life);
            Assert.Equal(before + (pays ? 4 : 0), player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false, 3, 3, false)]
    [InlineData(true, 3, 3, false)]
    [InlineData(false, 4, 2, false)]
    [InlineData(true, 4, 2, false)]
    [InlineData(false, 4, 3, true)]
    [InlineData(true, 4, 3, true)]
    public void LifePayment_OnCast_ReservesPendingDrawsAndLossOnce(bool stack, int life, int remaining, bool pays)
    {
        // The spell's own fee is affordable. Its second draw adds another mandatory loss.
        var listener = TableTestDecks.Creature("Cast listener", 1, new Effect(EffectKind.LifeGain, Trigger.NoncreatureCast, 1),
            new Effect(EffectKind.LifeLoss, Trigger.SecondCardDrawn, 1));
        var spell = Spell("Required draw", 0) with
        {
            Types = CardType.Instant,
            Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 2) { DrawLifeLoss = 2 }]
        };
        Run(stack, listener, null, (seat, player) =>
        {
            player.MillFromTop(player.Library.Length - remaining);
            seat.Life = life;
            int before = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Equal(life - (pays ? 3 : 2), seat.Life);
            Assert.Equal(before + (pays ? 2 : 1), player.Hand.Count);
        }, spell: spell);
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(false, 3, false)]
    [InlineData(true, 2, false)]
    [InlineData(true, 3, false)]
    [InlineData(true, 2, true)]
    [InlineData(true, 3, true)]
    [InlineData(false, 3, true)]
    public void LifePayment_KambalOnRivalTurn_ReservesOnlyPendingCasterLoss(bool stack, int life, bool printed)
    {
        var listener = TableTestDecks.Creature("Cast listener", 1, new Effect(EffectKind.LifeGain, Trigger.NoncreatureCast, 1));
        var rival = printed
            ? Profile(Card("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
                "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.",
                "{1}{W}{B}", 3)).Library[0]
            : TableTestDecks.Creature("Caster drain", 2, new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentCastsSpell, 2));
        // Legacy rules drain immediately, before the cast listener. Three life checks that settled loss isn't reserved again.
        Run(stack, listener, rival, (seat, player) =>
        {
            int before = player.Hand.Count;
            seat.Life = life;
            Assert.True(player.Cast(1, free: true));
            Assert.Null(seat.Loss);
            Assert.Equal(1, seat.Life);
            Assert.Equal(before - (life == 2 ? 1 : 0), player.Hand.Count);
        }, spell: Spell("Response", 0) with { Types = CardType.Instant }, rivalTurn: true);
    }

    [Theory]
    [InlineData(false, 3, false, false)]
    [InlineData(true, 3, false, false)]
    [InlineData(false, 4, true, false)]
    [InlineData(true, 4, true, false)]
    [InlineData(false, 3, false, true)]
    [InlineData(true, 3, false, true)]
    [InlineData(false, 4, true, true)]
    [InlineData(true, 4, true, true)]
    public void LifePayment_GainBeforeMandatoryLoss_AlwaysResolvesLoss(bool stack, int life, bool pays, bool drain)
    {
        var gain = drain
            ? new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 1) { DrainLifeGain = 1 }
            : new Effect(EffectKind.LifeGain, Trigger.Resolution, 1);
        var spell = Spell("Mixed life changes", 0) with
        {
            Types = CardType.Instant,
            Effects = [gain, new Effect(EffectKind.LifeLoss, Trigger.Resolution, 2)]
        };
        Run(stack, TableTestDecks.Creature("Draw listener", 1, new Effect(EffectKind.LifeLoss, Trigger.CardDrawn, 1)), null, (seat, player) =>
        {
            seat.Life = life;
            int before = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Equal(pays ? 1 : 2, seat.Life);
            Assert.Equal(before - (pays ? 0 : 1), player.Hand.Count);
        }, spell: spell);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void LifePayment_FoodSacrifice_RespectsAlreadyReservedDraw(bool stack, int remaining)
    {
        var listener = TableTestDecks.Creature("Sacrifice listener", 1, new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 1));
        Run(stack, listener, null, (seat, player) =>
        {
            player.MillFromTop(player.Library.Length - remaining);
            player.MakeTokens(GoldfishTokenType.Food, 1);
            seat.Game.StackPilot?.FinishModelAction();
            Assert.True(player.TryPayFoodForDraw(1, 1));
            Assert.Equal(1, player.Library.Length);
            Assert.Equal(remaining == 1 ? 41 : 40, seat.Life);
        });
    }

    [Theory]
    [InlineData(false, 5, false, 1, 0)]
    [InlineData(true, 5, false, 1, 0)]
    [InlineData(false, 7, false, 3, 0)]
    [InlineData(true, 7, false, 3, 0)]
    [InlineData(false, 8, false, 2, 1)]
    [InlineData(true, 8, false, 2, 1)]
    [InlineData(false, 8, true, 4, 0)]
    [InlineData(true, 8, true, 4, 0)]
    [InlineData(false, 10, true, 2, 1)]
    [InlineData(true, 10, true, 2, 1)]
    public void Reanimate_SurveilPayment_UsesRemainingLifeBeforeEntryAndDrawTriggers(
        bool stack, int life, bool drain, int expectedLife, int kept)
    {
        var data = Card("Starving Revenant", "Creature — Spirit Horror",
            "When this creature enters, surveil 2. Then for each card you put on top of your library, you draw a card and you lose 3 life.\n"
            + "Descend 8 — Whenever you draw a card, if there are eight or more permanent cards in your graveyard, target opponent loses 1 life and you gain 1 life.",
            "{2}{B}{B}", 4) with
        { Power = "4", Toughness = "4" };
        var listener = Profile(data).Library[0];
        Run(stack, listener, drain ? Drain : null, (seat, player) =>
        {
            player.DiscardCard(2);
            player.MillFromTop(8);
            var top = player.Library[^2..].ToArray();
            seat.Life = life;
            Assert.True(player.Cast(1, free: true));
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Contains(player.Board, permanent => permanent.Id == 2);
            Assert.Null(seat.Loss);
            Assert.Equal(expectedLife, seat.Life);
            Assert.Equal(kept, top.Count(player.Hand.Contains));
            Assert.Equal(2 - kept, top.Count(player.Graveyard.Contains));
        }, spell: GoldfishReanimationTests.Read(false), deploy: false);
    }

    [Theory]
    [InlineData(false, 2, 1, 1)]
    [InlineData(true, 2, 1, 1)]
    [InlineData(false, 4, 3, 1)]
    [InlineData(true, 4, 3, 1)]
    [InlineData(false, 5, 1, 2)]
    [InlineData(true, 5, 1, 2)]
    public void LifePayment_GainThenMandatoryDraw_CreditsGainOnce(bool stack, int life, int expectedLife, int draws)
    {
        var spell = Spell("Gain and draw", 0) with
        {
            Types = CardType.Instant,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1), new Effect(EffectKind.Draw, Trigger.Resolution, 1)]
        };
        Run(stack, TableTestDecks.Creature("Witness", 1), Drain, (seat, player) =>
        {
            seat.Life = life;
            int before = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Null(seat.Loss);
            Assert.Equal(expectedLife, seat.Life);
            Assert.Equal(before + draws - 1, player.Hand.Count);
        }, spell: spell);
    }

    [Theory]
    [InlineData(false, 2, true, 1, 1)]
    [InlineData(true, 2, true, 1, 1)]
    [InlineData(false, 4, true, 3, 1)]
    [InlineData(true, 4, true, 3, 1)]
    [InlineData(false, 5, true, 1, 2)]
    [InlineData(true, 5, true, 1, 2)]
    [InlineData(false, 4, false, 4, 2)]
    [InlineData(true, 4, false, 4, 2)]
    public void LifePayment_PairedTokenEntries_CreditsFirstGainOnceAndReservesSecondDraw(
        bool stack, int life, bool drain, int expectedLife, int draws)
    {
        var data = Card("Belladonna Took", "Legendary Creature — Halfling Citizen",
            "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
            + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
            "{1}{W}", 2) with
        { Power = "2", Toughness = "2" };
        var listener = Profile(data).Library[0];
        var spell = Profile(Card("Dragon Fodder", "Sorcery", "Create two 1/1 red Goblin creature tokens.", "{1}{R}", 2)).Library[0];
        Run(stack, listener, drain ? Drain : null, (seat, player) =>
        {
            int before = player.Hand.Count;
            seat.Life = life;
            Assert.True(player.Cast(1, free: true));
            seat.Game.StackPilot?.FinishModelAction();
            Assert.Null(seat.Loss);
            Assert.Equal(expectedLife, seat.Life);
            Assert.Equal(before + draws - 1, player.Hand.Count);
        }, spell: spell);
    }

    private static GoldfishCard Drain => TableTestDecks.Creature("Rival drain", 2,
        new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentDrawsCard, 2));

    private static void Run(bool stack, GoldfishCard listener, GoldfishCard? rival, Action<TableGame.Seat, GoldfishPlayer> check,
        int prior = 0, GoldfishCard? spell = null, bool deploy = true, bool rivalTurn = false)
    {
        var payer = TableTestDecks.Creature("Draw for life", 1,
            new Effect(EffectKind.DrawWithGainedLife, Trigger.LifeGained, 0) { AmountFromLifeEvent = true });
        var owner = Deck([payer], [spell ?? Land, listener, .. Enumerable.Repeat(Land, 25)]);
        var other = Deck([rival ?? Blank], [.. Enumerable.Repeat(Land, 25)]);
        var game = new TableGame([owner, other, Deck([Blank], []), Deck([Blank], [])], 7, 0, rivalTurn ? [1, 0, 2, 3] : [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var seat = game.Seats[0];
            if (prior > 0)
            {
                seat.Player.Draw(prior);
            }
            if (deploy)
            {
                TableTestDecks.AddCreature(seat, payer);
                TableTestDecks.AddCreature(seat, listener);
            }
            if (rival is not null)
            {
                TableTestDecks.AddCreature(game.Seats[1], rival);
            }
            check(seat, seat.Player);
            ran = true;
        });
        Assert.True(ran);
        Assert.Null(game.StackPilot?.StopReason);
    }
}
