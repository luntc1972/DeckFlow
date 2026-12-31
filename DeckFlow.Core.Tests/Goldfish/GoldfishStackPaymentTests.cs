using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks resolution-time payment offers in the scripted table scheduler.</summary>
public sealed class GoldfishStackPaymentTests
{
    private static GoldfishCard Study => Profile(Card("Rhystic Study", "Enchantment",
        "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3)).Library[0];

    private static GoldfishCard Sentinel => Profile(Card("Esper Sentinel", "Artifact Creature — Human Soldier",
        "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is this creature's power.",
        "{W}", 1) with
    { Power = "1", Toughness = "1" }).Library[0];

    private static GoldfishCard Beast => Body("Test Beast", 2, 5);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Cast_TwoOpposingStudies_OnlyFirstResolvedTaxGetsPaid(int first, int last)
    {
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [Pack(Beast, Island), Pack(Study), Pack(Study), Pack()], [0, first, last, 3]);
        FirstTurn(game, active =>
        {
            PlayIsland(active, 2);
            Deploy(game.Seats[first]);
            Deploy(game.Seats[last]);
            int before = game.Seats[first].Player.Hand.Count;

            Assert.True(active.Player.Cast(1, free: true));

            Assert.Equal(before + 1, game.Seats[first].Player.Hand.Count);
            Assert.Equal(before, game.Seats[last].Player.Hand.Count);
            Assert.True(Assert.Single(active.Player.Board, source => source.Land).Tapped);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
            Assert.Equal(0, pilot.Depth);
        });
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void Cast_ScriptCanSpendReservedMana_StillRequiresLegalPayment(bool insist, bool untapped, bool paid)
    {
        var pilot = new GoldfishStackPilot { ChooseTaxPayment = (_, _, _) => insist ? true : null };
        var game = Table(pilot, [Pack(Beast, Island), Pack(Study), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            var owner = game.Seats[1];
            Deploy(owner);
            PlayIsland(active, 2);
            var land = Assert.Single(active.Player.Board);
            land.Tapped = !untapped;
            int before = owner.Player.Hand.Count;
            pilot.SetPaymentPlan(0, new GoldfishCard.Cost { Generic = 1 });

            Assert.True(active.Player.Cast(1, free: true));

            Assert.Equal(before + (paid ? 0 : 1), owner.Player.Hand.Count);
            Assert.Equal(paid || !untapped, land.Tapped);
        });
    }

    [Fact]
    public void Cast_ReservedSourceIdsRetainedAcrossTriggers_CopiesCallerBuffer()
    {
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [Pack(Beast, Island), Pack(Study), Pack(Study), Pack()]);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            Deploy(game.Seats[2]);
            PlayIsland(active, 2);
            int[] reserved = [2];
            pilot.SetPaymentPlan(0, new GoldfishCard.Cost(), reserved);
            reserved[0] = 99;
            int before = game.Seats[1].Player.Hand.Count;

            Assert.True(active.Player.Cast(1, free: true));

            Assert.Equal(before + 1, game.Seats[2].Player.Hand.Count);
            Assert.Equal(before + 1, game.Seats[1].Player.Hand.Count);
            Assert.False(Assert.Single(active.Player.Board, source => source.Land).Tapped);
        });
    }

    [Fact]
    public void Cast_TaxAfterCasterLeaves_DrawsWithoutRequestingPayment()
    {
        var drain = TableTestDecks.Creature("Drain", 1, new GoldfishCard.Effect(
            GoldfishCard.EffectKind.TargetOpponentLifeLoss, GoldfishCard.Trigger.OpponentCastsSpell, 2));
        var pilot = new GoldfishStackPilot { ChooseTaxPayment = (_, _, _) => throw new InvalidOperationException() };
        var game = Table(pilot, [Pack(Beast), Pack(Study), Pack(drain), Pack()]);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            Deploy(game.Seats[2]);
            int before = game.Seats[1].Player.Hand.Count;
            active.Life = 2;

            Assert.False(active.Player.Cast(1, free: true));

            Assert.NotNull(active.Loss);
            Assert.Equal(before + 1, game.Seats[1].Player.Hand.Count);
        });
    }

    [Fact]
    public void Cast_OwnerDeclinesOptionalDraw_StillOffersPayerChoice()
    {
        var card = Study;
        var rule = Assert.Single(card.Rules);
        card = card with { Rules = [rule with { Actions = [rule.Actions[0] with { Choice = "decline" }] }] };
        int offers = 0;
        var pilot = new GoldfishStackPilot
        {
            ChooseTaxPayment = (_, _, _) =>
            {
                offers++;
                return false;
            },
        };
        var game = Table(pilot, [Pack(Beast), Pack(card), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            int before = game.Seats[1].Player.Hand.Count;

            Assert.True(active.Player.Cast(1, free: true));

            Assert.Equal(1, offers);
            Assert.Equal(before, game.Seats[1].Player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(0, false, 1, false)]
    [InlineData(1, false, 2, true)]
    [InlineData(1, true, 2, true)]
    public void Cast_SentinelAfterHigherTrigger_ChargesCurrentOrLastPower(int increase, bool bounce, int expectedPrice, bool draws)
    {
        TableGame.Seat sentinel = null!;
        int pendingPrice = -1;
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1))
        {
            ChooseTaxPayment = (payer, controller, price) =>
            {
                if (payer == 1 && controller == 3)
                {
                    // Simulate the higher frame changing Sentinel after both listeners were captured.
                    var source = Assert.Single(sentinel.Player.Board);
                    if (bounce)
                    {
                        source.TemporaryPower = increase;
                        sentinel.Player.ReturnToHand(source);
                        source.TemporaryPower = 0;
                        Deploy(sentinel);
                        Assert.Single(sentinel.Player.Board).TemporaryPower = 9;
                    }
                    else
                    {
                        GoldfishEffects.AddPowerCounters(sentinel.Player, source, increase);
                    }
                    return false;
                }
                if (controller == 2)
                {
                    pendingPrice = price;
                }
                return null;
            },
        };
        var counter = Interaction("Counter target spell.");
        var game = Table(pilot, [Pack(Beast), Pack(counter, Island, Island), Pack(Sentinel), Pack(Study)]);
        FirstTurn(game, active =>
        {
            sentinel = game.Seats[2];
            Deploy(sentinel);
            Deploy(game.Seats[3]);
            PlayIsland(game.Seats[1], 2);
            PlayIsland(game.Seats[1], 3);
            int before = sentinel.Player.Hand.Count;

            Assert.False(active.Player.Cast(1, free: true));

            Assert.Equal(expectedPrice, pendingPrice);
            Assert.Equal(before + (draws ? 1 : 0), sentinel.Player.Hand.Count);
            Assert.Equal(draws ? 1 : 0, game.Seats[1].Player.Board.Count(source => !source.Tapped));
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    [Fact]
    public void Cast_PlanInvalidatedByHigherTrigger_LowerTriggerConsultsCurrentReserve()
    {
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            ChooseTaxPayment = (payer, controller, _) =>
            {
                if (controller != 2)
                {
                    return null;
                }
                pilot.ClearPaymentPlan(payer);
                return false;
            },
        };
        var game = Table(pilot, [Pack(Beast, Island), Pack(Study), Pack(Study), Pack()]);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            Deploy(game.Seats[2]);
            PlayIsland(active, 2);
            pilot.SetPaymentPlan(0, new GoldfishCard.Cost { Generic = 1 });
            int before = game.Seats[1].Player.Hand.Count;

            Assert.True(active.Player.Cast(1, free: true));

            Assert.Equal(before + 1, game.Seats[2].Player.Hand.Count);
            Assert.Equal(before, game.Seats[1].Player.Hand.Count);
            Assert.True(Assert.Single(active.Player.Board, source => source.Land).Tapped);
        });
    }

    [Fact]
    public void CreateGame_PaymentPayloadContradictsPrintedLine_RejectsBeforePlay()
    {
        var card = Study;
        var rule = Assert.Single(card.Rules);
        card = card with { Rules = [rule with { Actions = [rule.Actions[0] with { Count = 2 }] }] };

        Assert.Throws<NotSupportedException>(() => Table(new GoldfishStackPilot(), [Pack(Beast), Pack(card), Pack(), Pack()]));
    }

    [Fact]
    public void CreateGame_PaymentRuleNamesAnotherLine_RejectsBeforePlay()
    {
        var card = Study;
        card = card with { Rules = [card.Rules[0] with { Line = "Whenever an opponent casts a spell, draw a card." }] };

        Assert.Throws<NotSupportedException>(() => Table(new GoldfishStackPilot(), [Pack(Beast), Pack(card), Pack(), Pack()]));
    }

    [Fact]
    public void CastNext_UnpayableCreature_LeavesManaHandAndAnswerScriptUntouched()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { RecordTrace = true };
        var game = Table(pilot, [Pack(Beast, Island), Pack(Interaction("Counter target spell."), Island), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            PlayIsland(active, 2);
            PlayIsland(game.Seats[1], 2);
            int before = active.Player.Hand.Count;

            Assert.Equal(GoldfishCastResult.None, active.Player.Policy.CastNext());

            Assert.Equal(before, active.Player.Hand.Count);
            Assert.Contains(1, active.Player.Hand);
            Assert.Equal(0, active.Player.SpellsCastThisTurn);
            Assert.False(Assert.Single(active.Player.Board).Tapped);
            Assert.Equal(1, pilot.UnusedAnswers);
            Assert.Equal(0, pilot.Depth);
            Assert.Empty(pilot.Trace);
        });
    }

    [Fact]
    public void CastNext_ReserveLeavesNoAffordableCreature_DoesNotSpendHeldMana()
    {
        var pilot = new GoldfishStackPilot();
        var counter = Interaction("Counter target spell.");
        var game = Table(pilot, [Pack(Body("Bear", 2, 2), counter, Island, Island), Pack(), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            active.OwnTurns = 4;
            PlayIsland(active, 3);
            PlayIsland(active, 4);
            Assert.NotNull(active.Player.Policy.TableReserve());

            Assert.Equal(GoldfishCastResult.None, active.Player.Policy.CastNext());

            Assert.All(active.Player.Board, source => Assert.False(source.Tapped));
            Assert.Contains(1, active.Player.Hand);
            Assert.Contains(2, active.Player.Hand);
            Assert.Equal(0, active.Player.SpellsCastThisTurn);
            Assert.Equal(0, pilot.EntryCount);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_ReserveForCounter_OnlyExplicitChoiceSpendsRemainingIslandOnStudy(bool chooseToPay)
    {
        var pilot = new GoldfishStackPilot { ChooseTaxPayment = (_, _, _) => chooseToPay ? true : null };
        var counter = Interaction("Counter target spell.");
        var game = Table(pilot, [Pack(Body("Bear", 2, 1), counter, Island, Island), Pack(Study), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            active.OwnTurns = 4;
            PlayIsland(active, 3);
            PlayIsland(active, 4);
            Deploy(game.Seats[1]);
            int before = game.Seats[1].Player.Hand.Count;
            Assert.NotNull(active.Player.Policy.TableReserve());

            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());

            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
            Assert.Equal(chooseToPay ? 2 : 1, active.Player.Board.Count(source => source.Land && source.Tapped));
            Assert.Equal(before + (chooseToPay ? 0 : 1), game.Seats[1].Player.Hand.Count);
            Assert.Equal(1, active.Player.SpellsCastThisTurn);
            Assert.DoesNotContain(1, active.Player.Hand);
            Assert.Contains(2, active.Player.Hand);
        });
    }

    [Fact]
    public void CastNext_PaidCreatureLeavesReservedIsland_ScriptCanCounterAnAnswer()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1), new StackAnswer(0, 2, 2));
        var counter = Interaction("Counter target spell.");
        var game = Table(pilot, [Pack(Body("Bear", 2, 1), counter, Island, Island), Pack(counter, Island), Pack(), Pack()]);
        FirstTurn(game, active =>
        {
            active.OwnTurns = 4;
            PlayIsland(active, 3);
            PlayIsland(active, 4);
            PlayIsland(game.Seats[1], 2);
            Assert.NotNull(active.Player.Policy.TableReserve());

            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());

            Assert.Equal(StackOutcome.Resolved, pilot.RootOutcome);
            Assert.Equal(StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(3));
            Assert.Equal(2, active.Player.SpellsCastThisTurn);
            Assert.Equal(2, active.Player.Board.Count(source => source.Land && source.Tapped));
            Assert.Equal(2, Assert.Single(active.Player.Graveyard));
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
        });
    }

    private static GoldfishDeck Pack(params GoldfishCard[] cards) => Deck([Blank], cards);

    private static TableGame Table(GoldfishStackPilot pilot, GoldfishDeck[] decks, int[]? order = null) =>
        new(decks, 7, 0, order ?? [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static void FirstTurn(TableGame game, Action<TableGame.Seat> act)
    {
        bool played = false;
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn == 1)
            {
                act(active);
                played = true;
            }
        });
        Assert.True(played);
    }

    private static void Deploy(TableGame.Seat seat)
    {
        Assert.True(seat.Player.Hand.Remove(1));
        seat.Player.Resolve(1);
    }

    private static void PlayIsland(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.EnterLand(id, forceTapped: false);
    }
}
