using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Replays the timing experiments from decision 0016 on actual scripted turns.</summary>
public sealed class GoldfishStackTableTests
{
    private static GoldfishCard Beast => Body("Test Beast", 2, 5);
    private static GoldfishCard Counter => Interaction("Counter target spell.");

    private static GoldfishCard Kambal => Profile(Card("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
        "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}{W}{B}", 3)
        with
    { Power = "2", Toughness = "3" }).Library[0];

    private static GoldfishCard Drain => Creature("Queued drain", 1,
        new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.OpponentCastsSpell, 2) { DrainLifeGain = 2 });

    /// <summary>Combines responder life, counter availability and the choice of drain handler.</summary>
    public static TheoryData<int, bool, bool> AnswerCases => new()
    {
        { 2, false, false },
        { 3, false, false },
        { 3, true, false },
        { 2, true, false },
        { 2, true, true },
    };

    /// <summary>Varies seat identity independently of turn order.</summary>
    public static TheoryData<int, bool> TriggerCases => new()
    {
        { 0, false },
        { 0, true },
        { 1, false },
        { 1, true },
    };

    /// <summary>Pins the T14 counter failure to the legacy scheduler.</summary>
    [Theory]
    [Trait("Scheduler", "T14")]
    [MemberData(nameof(AnswerCases))]
    public void Cast_T14Counter_RecordsSuccessEvenWhenResponderLeaves(int life, bool answer, bool queued) =>
        CounterScenario(life, answer, queued, expectedCounter: answer, pilot: null);

    /// <summary>Only a surviving counter can stop the creature, even when a drain was queued.</summary>
    [Theory]
    [MemberData(nameof(AnswerCases))]
    public void Cast_CounterspellRequiresSurvivingResponder_RecordsActualOutcome(int life, bool answer, bool queued)
    {
        var pilot = answer ? Pilot(new StackAnswer(1, 1, 1)) : Pilot();
        CounterScenario(life, answer, queued, expectedCounter: answer && life > 2, pilot: pilot);
    }

    private static void CounterScenario(int life, bool answer, bool queued, bool expectedCounter, GoldfishStackPilot? pilot)
    {
        var decks = new[] { Pack(queued ? Drain : Kambal, Beast), Pack(Counter, Island), Pack(), Pack() };
        var game = CreateGame(decks, [0, 2, 3, 1], pilot);
        FirstTurn(game, active =>
        {
            Assert.Equal(0, active.Position);
            var responder = game.Seats[1];
            Deploy(active);
            responder.Life = life;
            PlayIsland(responder);
            if (!answer)
            {
                Assert.True(responder.Player.Hand.Remove(1));
            }

            bool resolved = active.Player.Cast(2, free: true);

            bool eliminated = answer && life == 2;
            Assert.Equal(eliminated, responder.Loss is not null);
            if (eliminated)
            {
                Assert.Equal(new TableLoss(TableLossCause.Drain, active.Position, 1), responder.Loss);
            }
            Assert.Equal(answer ? 42 : 40, active.Life);
            Assert.Equal(answer ? 1 : 0, responder.Player.SpellsCastThisTurn);
            Assert.Equal(answer ? 1 : 0, responder.CounterspellsUsed);
            Assert.Equal(expectedCounter ? 1 : 0, active.SpellsCountered);
            Assert.Equal(!expectedCounter, resolved);
            Assert.Equal(!expectedCounter, HasBeast(active));
            if (pilot is not null)
            {
                CheckRoot(pilot, expectedCounter ? StackOutcome.Countered : StackOutcome.Resolved, StackExit.Decision);
                if (answer)
                {
                    Assert.Equal(eliminated ? StackOutcome.RemovedWithPlayer : StackOutcome.Resolved, pilot.Outcome(2));
                }
                if (!eliminated)
                {
                    Assert.Equal(answer, Assert.Single(responder.Player.Board, p => p.Land).Tapped);
                }
            }
        });
    }

    /// <summary>Pins the T14 early entries and FIFO trigger outcomes to the legacy scheduler.</summary>
    [Theory]
    [Trait("Scheduler", "T14")]
    [MemberData(nameof(TriggerCases))]
    public void Cast_T14NestedTriggers_EntersEarlyAndIgnoresTurnOrder(int gain, bool gainLast) =>
        NestedScenario(gain, gainLast, expectedWinner: 1 - gain, pilot: null);

    /// <summary>A trigger produced by gaining life resolves above the remaining cast trigger.</summary>
    [Theory]
    [MemberData(nameof(TriggerCases))]
    public void Cast_SimultaneousCastTriggers_ResolvesNewWaveBeforeOlderTrigger(int gain, bool gainLast) =>
        NestedScenario(gain, gainLast, expectedWinner: gainLast ? gain : 1 - gain, pilot: Pilot());

    private static void NestedScenario(int gain, bool gainLast, int expectedWinner, GoldfishStackPilot? pilot)
    {
        int lethal = 1 - gain;
        int[] order = gainLast ? [2, lethal, gain, 3] : [2, gain, lethal, 3];
        var decks = new[] { Pack(), Pack(), Pack(Beast), Pack() };
        decks[gain] = Pack(Creature("Gain", 1,
            new Effect(EffectKind.LifeGain, Trigger.OpponentCastsSpell, 1),
            new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 40)));
        decks[lethal] = Pack(Creature("Lethal", 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.OpponentCastsSpell, 40)));
        var game = CreateGame(decks, order, pilot);
        FirstTurn(game, active =>
        {
            Assert.Equal(2, active.Position);
            Deploy(game.Seats[gain]);
            Deploy(game.Seats[lethal]);
            game.Seats[gain].Life = 39;

            active.Player.Cast(1, free: true);

            Assert.NotNull(game.Winner);
            Assert.Equal(expectedWinner, game.Winner.Position);
            Assert.Equal(pilot is null, HasBeast(active));
            if (pilot is not null)
            {
                CheckRoot(pilot, StackOutcome.RemovedWithPlayer, StackExit.Finished);
            }
        });
    }

    /// <summary>Checks distinct and shared counter targets, including the fate of a paid answer.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_TwoCounters_RechecksTargetAndFinalizesEachSpellOnce(bool counterTheCounter)
    {
        var pilot = Pilot(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, counterTheCounter ? 2 : 1));
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(Counter, Island), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var first = game.Seats[1];
            var second = game.Seats[2];
            PlayIsland(first);
            PlayIsland(second);

            Assert.Equal(counterTheCounter, active.Player.Cast(1, free: true));

            CheckRoot(pilot, counterTheCounter ? StackOutcome.Resolved : StackOutcome.Countered, StackExit.Decision);
            Assert.Equal(counterTheCounter ? StackOutcome.Countered : StackOutcome.AllTargetsIllegal, pilot.Outcome(2));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(3));
            Assert.Equal(3, pilot.Trace.Count(line => line.StartsWith("Complete ", StringComparison.Ordinal)));
            Assert.Equal(counterTheCounter, HasBeast(active));
            Assert.Equal(counterTheCounter ? 0 : 1, active.SpellsCountered);
            Assert.Equal(counterTheCounter ? 1 : 0, first.SpellsCountered);
            Assert.Equal(0, second.SpellsCountered);
            Assert.Equal(counterTheCounter ? Array.Empty<int>() : new[] { 1 }, active.Player.Graveyard);
            foreach (var responder in new[] { first, second })
            {
                Assert.Equal(1, responder.CounterspellsUsed);
                Assert.Equal(1, Assert.Single(responder.Player.Graveyard));
                Assert.Equal(1, responder.Player.SpellsCastThisTurn);
                Assert.DoesNotContain(1, responder.Player.Hand);
                Assert.True(Assert.Single(responder.Player.Board, p => p.Land).Tapped);
            }
        });
    }

    /// <summary>The turn driver continues after a queued drain removes the active caster.</summary>
    [Fact]
    public void Cast_ActiveCasterLeaves_ContinuesToNextLivingPlayer()
    {
        var pilot = Pilot();
        var game = CreateGame([Pack(Beast), Pack(), Pack(Drain), Pack()], [0, 3, 2, 1], pilot);
        var turns = new List<int>();
        game.Run(CancellationToken.None, active =>
        {
            turns.Add(active.Position);
            if (game.Turn != 1)
            {
                return;
            }
            Deploy(game.Seats[2]);
            active.Life = 2;

            Assert.False(active.Player.Cast(1, free: true));

            Assert.NotNull(active.Loss);
            Assert.False(game.Finished);
            Assert.False(HasBeast(active));
            CheckRoot(pilot, StackOutcome.RemovedWithPlayer, StackExit.ActiveDeparted);
        });
        Assert.Equal(0, turns[0]);
        Assert.Equal(3, turns[1]);
        Assert.DoesNotContain(0, turns.Skip(1));
    }

    /// <summary>Legitimate repeated triggers can win. Exhausting the allowance cannot produce a winner.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(2000, false)]
    public void Cast_RepeatingGainAndDrain_FinishesOrStopsWithoutInventingAWinner(int opposingLife, bool finishes)
    {
        var engine = Creature("Repeating drain", 1,
            new Effect(EffectKind.LifeGain, Trigger.OpponentCastsSpell, 1),
            new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 1),
            new Effect(EffectKind.LifeGain, Trigger.OpponentLifeLost, 1));
        var pilot = Pilot();
        var game = CreateGame([Pack(Beast), Pack(engine), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var owner = game.Seats[1];
            Deploy(owner);
            foreach (var opponent in game.Seats.Where(seat => seat != owner))
            {
                opponent.Life = opposingLife;
            }

            Assert.False(active.Player.Cast(1, free: true));

            Assert.False(HasBeast(active));
            Assert.Equal(finishes, game.Usable);
            if (finishes)
            {
                Assert.Same(owner, game.Winner);
                Assert.Equal(42, owner.Life);
                CheckRoot(pilot, StackOutcome.RemovedWithPlayer, StackExit.Finished);
            }
            else
            {
                Assert.Null(game.Winner);
                Assert.All(game.Seats, seat => Assert.Null(seat.Loss));
                Assert.True(owner.Life > 42);
                CheckRoot(pilot, StackOutcome.Stopped, StackExit.Stopped);
                Assert.Contains(pilot.Trace, line => line.Contains("Trigger limit", StringComparison.Ordinal));
            }
        });
        Assert.Equal(finishes, game.Usable);
        if (!finishes)
        {
            Assert.Null(game.Winner);
        }
    }

    /// <summary>The scripted scheduler must reject unsupported generic effects and mana abilities before dealing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateGame_UnsupportedAbility_RejectsEntireDeckBeforePlay(bool manaSource)
    {
        var card = manaSource ? Creature("Mana source", 1) with { PermanentMana = new Mana(ManaColor.Blue, 1) }
            : Creature("Draw watcher", 1, new Effect(EffectKind.Draw, Trigger.OpponentCastsSpell, 1));
        var pilot = Pilot();

        var error = Assert.Throws<NotSupportedException>(() =>
            CreateGame([Pack(Beast), Pack(), Pack(), Pack(card)], [0, 1, 2, 3], pilot));

        Assert.Contains(card.Name, error.Message);
        Assert.Empty(pilot.Trace);
    }

    /// <summary>A scripted answer is a proposal that still requires an available mana source.</summary>
    [Fact]
    public void Cast_CounterWithOnlyTappedIsland_LeavesAnswerUnspentAndCreatureResolves()
    {
        var pilot = Pilot(new StackAnswer(1, 1, 1));
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var responder = game.Seats[1];
            Assert.True(responder.Player.Hand.Remove(2));
            responder.Player.EnterLand(2, forceTapped: true);
            var land = Assert.Single(responder.Player.Board, p => p.Land);
            Assert.True(land.Tapped);

            Assert.True(active.Player.Cast(1, free: true));

            CheckRoot(pilot, StackOutcome.Resolved, StackExit.Decision);
            Assert.True(HasBeast(active));
            Assert.Equal(0, active.SpellsCountered);
            Assert.Equal(0, responder.CounterspellsUsed);
            Assert.Equal(0, responder.Player.SpellsCastThisTurn);
            Assert.Contains(1, responder.Player.Hand);
            Assert.True(land.Tapped);
            Assert.Single(pilot.Trace, line => line.StartsWith("Commit ", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void ApplyLifeBatch_OutsidePilotCast_RejectsBeforeMutation()
    {
        var game = CreateGame([Pack(), Pack(), Pack(), Pack()], [0, 1, 2, 3], Pilot());
        FirstTurn(game, active =>
        {
            Assert.Throws<NotSupportedException>(() =>
                game.ApplyLifeBatch([new TableGame.LifeChange(active.Position, -40, 1, TableLossCause.Drain)]));
            Assert.Equal(40, active.Life);
            Assert.Null(active.Loss);
        });
    }

    [Fact]
    public void Cast_SecondDrainAfterCasterDeparts_StillGainsLife()
    {
        var pilot = Pilot();
        var game = CreateGame([Pack(Beast), Pack(Drain), Pack(Drain), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            Deploy(game.Seats[2]);
            active.Life = 2;
            Assert.False(active.Player.Cast(1, free: true));
            CheckRoot(pilot, StackOutcome.RemovedWithPlayer, StackExit.ActiveDeparted);
            Assert.Equal(42, game.Seats[2].Life);
            Assert.Equal(42, game.Seats[1].Life);
        });
    }

    [Fact]
    public void Cast_UnpayableFirstAnswer_AllowsSecondSeatToCounter()
    {
        var pilot = Pilot(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 1));
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(Counter, Island), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(game.Seats[1]);
            PlayIsland(game.Seats[2]);
            Assert.Single(game.Seats[1].Player.Board).Tapped = true;

            Assert.False(active.Player.Cast(1, free: true));
            CheckRoot(pilot, StackOutcome.Countered, StackExit.Decision);
            Assert.Equal(0, game.Seats[1].CounterspellsUsed);
            Assert.Contains(1, game.Seats[1].Player.Hand);
            Assert.Equal(1, game.Seats[2].CounterspellsUsed);
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Contains(pilot.Trace, line => line.StartsWith("Reject seat=1", StringComparison.Ordinal)
                && line.Contains("cannot pay", StringComparison.Ordinal));
            Assert.True(Assert.Single(game.Seats[2].Player.Board).Tapped);
        });
    }

    [Fact]
    public void CreateGame_RuleWithAdditionalUnmodeledLine_RejectsBeforePlay()
    {
        var extra = Kambal with { OracleText = Kambal.OracleText + "\nWhenever you draw a card, you gain 1 life." };
        Assert.Throws<NotSupportedException>(() => CreateGame([Pack(extra), Pack(), Pack(), Pack()], [0, 1, 2, 3], Pilot()));
    }

    [Fact]
    public void TryReserveImmediateReaction_PilotAttached_RejectsLegacyDispatch()
    {
        var pilot = Pilot();
        var queue = new GoldfishTriggerQueue(shared: true, stackPilot: pilot);
        Assert.Throws<InvalidOperationException>(() => queue.TryReserveImmediateReaction());
        Assert.Equal(1, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void AnswerSpell_PilotActive_BlocksLegacyResponseBeforePayment()
    {
        var pilot = Pilot();
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var responder = game.Seats[1];
            PlayIsland(responder);
            Assert.Throws<InvalidOperationException>(() => active.Player.Driver.AnswerSpell(Beast, false));
            Assert.Equal(1, pilot.LegacyDispatchAttempts);
            Assert.Contains(1, responder.Player.Hand);
            Assert.False(Assert.Single(responder.Player.Board).Tapped);
            Assert.Equal(0, responder.CounterspellsUsed);
            Assert.Equal(0, active.SpellsCountered);
        });
    }

    [Fact]
    public void Cast_ActionLimitRejectsCounter_PreservesPaymentAndScript()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { ActionLimit = 1, RecordTrace = true };
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var responder = game.Seats[1];
            PlayIsland(responder);
            Assert.False(active.Player.Cast(1, free: true));
            CheckRoot(pilot, StackOutcome.Stopped, StackExit.Stopped);
            Assert.Equal("Action limit", pilot.StopReason);
            Assert.Equal(1, pilot.UnusedAnswers);
            Assert.Contains(1, responder.Player.Hand);
            Assert.False(Assert.Single(responder.Player.Board).Tapped);
            Assert.Equal(0, responder.CounterspellsUsed);
        });
    }

    [Fact]
    public void Cast_TwoActiveTurns_RetainsFrameIdentitiesAndRenewsActionAllowance()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(2, 1, 1), new StackAnswer(3, 1, 3, Turn: 2))
        {
            ActionLimit = 2,
        };
        var game = CreateGame([Pack(Beast), Pack(Beast), Pack(Counter, Island), Pack(Counter, Island)], [0, 1, 2, 3], pilot);
        int casts = 0;
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn > 2)
            {
                return;
            }
            PlayIsland(game.Seats[game.Turn + 1]);
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(StackExit.Decision, pilot.Exit);
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.Equal(2 - game.Turn, pilot.UnusedAnswers);
            casts++;
        });
        Assert.Equal(2, casts);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
        Assert.Equal(StackOutcome.Countered, pilot.Outcome(1));
        Assert.Equal(StackOutcome.Resolved, pilot.Outcome(2));
        Assert.Equal(StackOutcome.Countered, pilot.Outcome(3));
        Assert.Equal(StackOutcome.Resolved, pilot.Outcome(4));
    }

    [Fact]
    public void Cast_TwoSpellsOnOneTurn_ReservesAnswerForSecondRoot()
    {
        var pilot = Pilot(new StackAnswer(1, 1, 2, RootId: 2));
        var game = CreateGame([Pack(Beast, Beast), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(game.Seats[1]);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(1, pilot.UnusedAnswers);
            Assert.False(active.Player.Cast(2, free: true));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(1));
            Assert.Equal(StackOutcome.Countered, pilot.Outcome(2));
            Assert.Equal(0, pilot.UnusedAnswers);
        });
    }

    [Fact]
    public void Cast_RootExceedsActionLimit_ReportsStoppedAndPreservesHand()
    {
        var pilot = new GoldfishStackPilot { ActionLimit = 1 };
        var game = CreateGame([Pack(Beast, Beast), Pack(), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            Assert.True(active.Player.Cast(1, free: true));
            Assert.False(active.Player.Cast(2, free: true));
            Assert.Equal(StackExit.Stopped, pilot.Exit);
            Assert.Equal(StackOutcome.Stopped, pilot.RootOutcome);
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(1));
            Assert.Contains(2, active.Player.Hand);
        });
    }

    [Fact]
    public void Cast_TwoKambalsAfterCounter_OnlyFirstDrainEliminatesButBothGain()
    {
        var pilot = Pilot(new StackAnswer(0, 1, 1));
        var game = CreateGame([Pack(Counter, Island), Pack(Kambal), Pack(Kambal), Pack(Beast)], [3, 0, 1, 2], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(game.Seats[0]);
            game.Seats[0].Life = 2;
            Deploy(game.Seats[1]);
            Deploy(game.Seats[2]);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(new TableLoss(TableLossCause.Drain, 2, 1), game.Seats[0].Loss);
            Assert.Equal(42, game.Seats[1].Life);
            Assert.Equal(42, game.Seats[2].Life);
            CheckRoot(pilot, StackOutcome.Resolved, StackExit.Decision);
        });
    }

    [Fact]
    public void Cast_RejectedAnswerThenLegalAnswerAtSameSeat_PaysOnceAndCounters()
    {
        var pilot = Pilot(new StackAnswer(1, 1, 99), new StackAnswer(1, 1, 1));
        var game = CreateGame([Pack(Beast), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var responder = game.Seats[1];
            PlayIsland(responder);
            Assert.False(active.Player.Cast(1, free: true));

            CheckRoot(pilot, StackOutcome.Countered, StackExit.Decision);
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(1, responder.CounterspellsUsed);
            Assert.Equal(1, responder.Player.SpellsCastThisTurn);
            Assert.True(Assert.Single(responder.Player.Board).Tapped);
            Assert.Equal(1, Assert.Single(responder.Player.Graveyard));
            Assert.Single(pilot.Trace, line => line.StartsWith("Reject seat=1", StringComparison.Ordinal));
            Assert.Contains(pilot.Trace, line => line.StartsWith("Commit 2 parent=1 ", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_TwoTriggersWithSameController_ResolvesChosenOrderAndTracesParents(bool gainFirst)
    {
        var listener = Creature("Two triggers", 1,
            new Effect(EffectKind.LifeGain, Trigger.OpponentCastsSpell, 1),
            new Effect(EffectKind.OpponentLifeLoss, Trigger.OpponentCastsSpell, 40),
            new Effect(EffectKind.OpponentLifeLoss, Trigger.LifeGained, 40));
        var pilot = new GoldfishStackPilot
        {
            RecordTrace = true,
            TriggerRank = gainFirst ? static frame => (frame.Payload.Effect?.Kind == EffectKind.LifeGain ? 1 : 0) : null,
        };
        var game = CreateGame([Pack(Beast), Pack(listener), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            var owner = game.Seats[1];
            Deploy(owner);
            Assert.False(active.Player.Cast(1, free: true));

            CheckRoot(pilot, StackOutcome.RemovedWithPlayer, StackExit.Finished);
            Assert.Same(owner, game.Winner);
            Assert.Equal(gainFirst ? 41 : 40, owner.Life);
            Assert.Equal(gainFirst ? StackOutcome.Resolved : StackOutcome.GameEnded, pilot.Outcome(2));
            Assert.Equal(gainFirst ? StackOutcome.GameEnded : StackOutcome.Resolved, pilot.Outcome(3));
            Assert.Contains(pilot.Trace, line => line.StartsWith("Commit 1 parent=0 ", StringComparison.Ordinal));
            Assert.Contains(pilot.Trace, line => line.StartsWith("Trigger 2 parent=1 ", StringComparison.Ordinal));
            Assert.Contains(pilot.Trace, line => line.StartsWith("Trigger 3 parent=1 ", StringComparison.Ordinal));
            if (gainFirst)
            {
                Assert.Equal(StackOutcome.Resolved, pilot.Outcome(4));
                Assert.Contains(pilot.Trace, line => line.StartsWith("Trigger 4 parent=2 ", StringComparison.Ordinal));
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_PaidPermanent_PaysOnceEvenIfCountered(bool countered)
    {
        var pilot = countered ? Pilot(new StackAnswer(1, 1, 1)) : Pilot();
        var spell = Body("Small Beast", 1, 1);
        var game = CreateGame([Pack(spell, Island, Island), Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(active);
            Assert.True(active.Player.Hand.Remove(3));
            active.Player.EnterLand(3, forceTapped: false);
            PlayIsland(game.Seats[1]);

            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Equal(1, active.Player.SpellsCastThisTurn);
            Assert.Single(active.Player.Board, p => p.Land && p.Tapped);
            Assert.Single(active.Player.Board, p => p.Land && !p.Tapped);
            Assert.DoesNotContain(1, active.Player.Hand);
            CheckRoot(pilot, countered ? StackOutcome.Countered : StackOutcome.Resolved, StackExit.Decision);
        });
    }

    [Fact]
    public void CastNext_CappedSecondPaidCast_PreservesHandAndUntappedLand()
    {
        var pilot = new GoldfishStackPilot { ActionLimit = 1 };
        var game = CreateGame([Pack(Beast, Island, Body("Small Beast", 1, 1)), Pack(), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(active);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(GoldfishCastResult.None, active.Player.Policy.CastNext());
            Assert.Equal(StackExit.Stopped, pilot.Exit);
            Assert.Single(active.Player.Board, p => p.Land && !p.Tapped);
            Assert.Contains(3, active.Player.Hand);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_CommanderOutsideHand_RecordsCommandZoneCastAndTax(bool countered)
    {
        var pilot = countered ? Pilot(new StackAnswer(1, 1, 1)) : Pilot();
        var deck = Deck([Body("Captain", 2, 1)], [Blank, Island]);
        var game = CreateGame([deck, Pack(Counter, Island), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            PlayIsland(active);
            PlayIsland(game.Seats[1]);
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            CheckRoot(pilot, countered ? StackOutcome.Countered : StackOutcome.Resolved, StackExit.Decision);
            Assert.Equal(!countered, active.Player.CommanderInPlay[0]);
            active.Player.CostToPay(0, out int tax);
            Assert.Equal(2, tax);
            Assert.Empty(active.Player.Graveyard);
            Assert.DoesNotContain(0, active.Player.Hand);
        });
    }

    [Fact]
    public void CastNext_TargetedCardRequiresScript_SkipsUntilTargetsProvided()
    {
        var spell = Interaction("Return target creature to its owner's hand.\nDraw a card.", "Instant", "{2}{U}");
        var pilot = Pilot();
        var game = CreateGame([Pack(spell, Island, Island, Island, Body("Small Beast", 2, 1)),
            Pack(Beast), Pack(), Pack()], [0, 1, 2, 3], pilot);
        FirstTurn(game, active =>
        {
            Deploy(game.Seats[1]);
            for (int id = 2; id <= 4; id++)
            {
                Assert.True(active.Player.Hand.Remove(id));
                active.Player.EnterLand(id, forceTapped: false);
            }

            Assert.False(active.Player.Driver.CanPlay(spell));
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Contains(1, active.Player.Hand);
            Assert.DoesNotContain(5, active.Player.Hand);
        });
    }

    private static void CheckRoot(GoldfishStackPilot pilot, StackOutcome expected, StackExit exit)
    {
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
        Assert.Equal(expected, pilot.RootOutcome);
        Assert.Equal(expected, pilot.Outcome(1));
        Assert.Equal(exit, pilot.Exit);
        Assert.Equal(0, pilot.Depth);
        int entries = expected == StackOutcome.Resolved ? 1 : 0;
        Assert.Equal(entries, pilot.EntryCount);
        Assert.Equal(entries, pilot.Trace.Count(line => line.StartsWith("Enter ", StringComparison.Ordinal)));
    }

    private static GoldfishStackPilot Pilot(params StackAnswer[] answers) => new(answers) { RecordTrace = true };

    private static GoldfishDeck Pack(params GoldfishCard[] cards) => Deck([Blank], cards);

    private static TableGame CreateGame(GoldfishDeck[] decks, int[] order, GoldfishStackPilot? pilot) =>
        new(decks, 7, 0, order, new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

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

    private static void PlayIsland(TableGame.Seat seat)
    {
        Assert.True(seat.Player.Hand.Remove(2));
        seat.Player.EnterLand(2, forceTapped: false);
    }

    private static bool HasBeast(TableGame.Seat seat) => seat.Player.Board.Any(p => p.Card.Name == "Test Beast");
}
