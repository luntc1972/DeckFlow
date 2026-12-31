using DeckFlow.Core.Goldfish;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises timing independently of card selection and table effects.</summary>
public sealed class GoldfishStackTests
{
    /// <summary>Turn order and placement choices apply within each batch, and nested triggers go above older ones.</summary>
    [Fact]
    public void Advance_TurnOrderControllerChoiceAndNestedTrigger_ResolveByWave()
    {
        var host = new Host
        {
            Order = frame => frame.Payload == 20 ? 1 : 0,
            Effect = (stack, frame) =>
            {
                if (frame.Payload == 10)
                {
                    stack.Capture(0, 99);
                }
                return StackOutcome.Resolved;
            },
        };
        var stack = host.Stack;
        int root = stack.Commit(0, 50);
        stack.Capture(1, 10);
        stack.Capture(2, 20);
        stack.Capture(0, 30);
        stack.Capture(2, 21);
        stack.Capture(2, 22);

        Assert.Equal(StackExit.Decision, stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal([10, 99, 20, 22, 21, 30, 50], host.Executed.Select(frame => frame.Payload));
        Assert.Equal(host.Executed[0].Id, host.Executed[1].CauseId);
        Assert.Equal(root, host.Executed[0].CauseId);
        Assert.Equal(0, host.Executed[^1].CauseId);
        Assert.Equal(StackOutcome.Resolved, stack.Outcome(root));
        Assert.Equal(0, stack.Depth);
        Assert.Equal(0, stack.TopId);
    }

    /// <summary>A response resets passes and the active player receives priority after resolution.</summary>
    [Fact]
    public void Advance_ResponseAfterResolution_RestartsPassesWithResponder()
    {
        int replies = 0;
        var host = new Host
        {
            Policy = (stack, seat) =>
            {
                if (stack.Depth == 1 && (replies == 0 && seat == 2 || replies == 1 && seat == 0))
                {
                    stack.Commit(seat, ++replies);
                    return true;
                }
                return false;
            },
        };
        int root = host.Stack.Commit(0, 10);
        Assert.Equal(StackExit.Decision, host.Stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal([0, 2, 2, 1, 0, 0, 0, 2, 1, 0, 2, 1], host.Priority);
        Assert.Equal([1, 2, 10], host.Executed.Select(frame => frame.Payload));
        Assert.All(host.Executed.Take(2), frame => Assert.Equal(root, frame.CauseId));
    }

    /// <summary>An instructed cast commits during resolution and waits for the current effect to finish.</summary>
    [Fact]
    public void Advance_InstructedCast_FinishesCurrentEffectBeforeNewTriggersAndPriority()
    {
        var log = new List<string>();
        var host = new Host
        {
            Policy = (_, seat) =>
            {
                log.Add($"pass {seat}");
                return false;
            },
            Effect = (stack, frame) =>
            {
                if (frame.Payload == 10)
                {
                    int child = stack.Commit(1, 20);
                    log.Add("cast");
                    var castTrigger = stack.Capture(0, 31, causeId: child);
                    log.Add("gain");
                    var gainTrigger = stack.Capture(0, 30);
                    Assert.Equal(child, castTrigger.CauseId);
                    Assert.Equal(frame.Id, gainTrigger.CauseId);
                    Assert.NotEqual(castTrigger.Id, gainTrigger.Id);
                    Assert.Throws<InvalidOperationException>(() => stack.AdvanceToEmptyStackDecision(child));
                    log.Add("finish");
                }
                return StackOutcome.Resolved;
            },
            Order = _ =>
            {
                log.Add("place");
                return 0;
            },
        };
        int root = host.Stack.Commit(0, 10);

        Assert.Equal(StackExit.Decision, host.Stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal(["cast", "gain", "finish", "place", "place", "pass 0"], log.Skip(3).Take(6));
        Assert.Equal([10, 30, 31, 20], host.Executed.Select(frame => frame.Payload));
        Assert.Equal(root, host.Executed[1].CauseId);
        Assert.Equal(host.Executed[3].Id, host.Executed[2].CauseId);
        Assert.Equal(root, host.Executed[3].CauseId);
    }

    /// <summary>An absent active player cannot make decisions for the remaining turn.</summary>
    [Fact]
    public void Advance_ActivePlayerLeaves_SurvivorsResolveAndPassOnEmpty()
    {
        var host = new Host();
        var stack = host.Stack;
        int root = stack.Commit(0, 10);
        stack.Capture(0, 20);
        stack.Capture(2, 30);
        host.Dead.Add(0);

        Assert.Equal(StackExit.ActiveDeparted, stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal(StackOutcome.RemovedWithPlayer, stack.Outcome(root));
        Assert.Equal([30], host.Executed.Select(frame => frame.Payload));
        Assert.Equal([2, 1, 2, 1], host.Priority);
        Assert.Equal(2, host.Done.Count(item => item.Result == StackOutcome.RemovedWithPlayer));
    }

    /// <summary>No waiting trigger resolves until state actions stabilize.</summary>
    [Fact]
    public void Advance_StateActionsRepeatBeforePlacementAndPriority_AllTriggersShareWave()
    {
        int wave = 0;
        var host = new Host
        {
            Apply = stack =>
            {
                if (++wave > 2)
                {
                    return false;
                }
                stack.Capture(0, wave);
                return true;
            },
        };

        int root = host.Stack.Commit(0, 30);
        Assert.Equal(StackExit.Decision, host.Stack.AdvanceToEmptyStackDecision(root));
        Assert.Equal([2, 1, 30], host.Executed.Select(frame => frame.Payload));
    }

    /// <summary>Only the first resolving counter can remove the chosen stack object.</summary>
    [Fact]
    public void Counter_SecondCounterTargetsRemovedSpell_SuccessRecordedOnce()
    {
        int root = 0;
        int replies = 0;
        var host = new Host
        {
            Policy = (stack, seat) =>
            {
                if (seat == 0 || replies == 2 || seat == 2 && replies == 1)
                {
                    return false;
                }
                stack.Commit(seat, ++replies);
                return true;
            },
            Effect = (stack, _) => stack.Counter(root) ? StackOutcome.Resolved : StackOutcome.AllTargetsIllegal,
        };
        root = host.Stack.Commit(0, 10);

        Assert.Equal(StackExit.Decision, host.Stack.AdvanceToEmptyStackDecision(root));

        Assert.False(host.Stack.TryGet(root, out _));
        Assert.Equal(StackOutcome.Countered, host.Stack.Outcome(root));
        Assert.Equal([StackOutcome.Countered, StackOutcome.Resolved, StackOutcome.AllTargetsIllegal],
            host.Done.Select(entry => entry.Result));
    }

    /// <summary>Repeated legal triggers can win, but crossing the limit must produce an incomplete simulation.</summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void Advance_RepeatSameAbility_FiniteChainWinsOrExhaustsTurn(int life, bool stopped)
    {
        int remaining = life;
        var host = new Host(3)
        {
            Effect = (stack, frame) =>
            {
                if (--remaining > 0)
                {
                    stack.Capture(frame.Controller, frame.Payload);
                }
                return StackOutcome.Resolved;
            },
            GameOver = () => remaining == 0,
        };
        int root = host.Stack.Commit(0, 10);
        host.Stack.Capture(2, 20);

        Assert.Equal(stopped ? StackExit.Stopped : StackExit.Finished, host.Stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal(stopped, host.Stack.Stopped);
        Assert.Equal(!stopped, host.Finished);
        Assert.Equal(3, host.Executed.Count);
        Assert.Equal(stopped ? StackOutcome.Stopped : StackOutcome.GameEnded, host.Stack.Outcome(root));
        Assert.Equal(0, host.Stack.Depth);
    }

    /// <summary>The budget resets once per turn and captured triggers pay only once.</summary>
    [Fact]
    public void BeginTurn_AfterTurnLimitReachedExactly_RestoresCaptureAllowance()
    {
        var host = new Host(1);
        var stack = host.Stack;
        int first = stack.Commit(0, 1);
        stack.Capture(2, 2);
        Assert.Equal(StackExit.Decision, stack.AdvanceToEmptyStackDecision(first));
        Assert.Equal(StackExit.AllPassed, stack.AdvanceAfterPass());

        stack.BeginTurn(1);
        int second = stack.Commit(1, 3);
        stack.Capture(0, 4);
        Assert.Equal(StackExit.Decision, stack.AdvanceToEmptyStackDecision(second));
        Assert.True(second > first);
        Assert.Equal([2, 1, 4, 3], host.Executed.Select(frame => frame.Payload));
    }

    /// <summary>A pending trigger can eliminate the caster and still allow a later trigger to finish the game.</summary>
    [Fact]
    public void Advance_CasterLeavesBeforeGameEnds_PreservesDepartureAndStopsUnresolvedWork()
    {
        var host = new Host();
        host.Effect = (_, frame) =>
        {
            host.Dead.Add(frame.Payload);
            return StackOutcome.Resolved;
        };
        host.GameOver = () => host.Dead.Count == 2;

        int root = host.Stack.Commit(0, 10);
        host.Stack.Capture(2, 30);
        host.Stack.Capture(2, 1);
        host.Stack.Capture(1, 0);

        Assert.Equal(StackExit.Finished, host.Stack.AdvanceToEmptyStackDecision(root));
        Assert.Equal(StackOutcome.RemovedWithPlayer, host.Stack.Outcome(root));
        Assert.Equal([0, 1], host.Executed.Select(frame => frame.Payload));
        Assert.Equal(4, host.Done.Count);
        Assert.Contains(host.Done, item => item.Frame.Payload == 30 && item.Result == StackOutcome.GameEnded);
        Assert.False(host.Stack.Stopped);
    }

    /// <summary>Placement cannot absorb new observations into the current APNAP batch.</summary>
    [Fact]
    public void Advance_NewObservationDuringPlacement_AddsSeparateWave()
    {
        var host = new Host();
        host.Order = frame =>
        {
            if (frame.Payload == 1)
            {
                host.Stack.Capture(0, 2, frame.Id);
            }
            return 0;
        };
        int root = host.Stack.Commit(0, 10);
        host.Stack.Capture(0, 1);
        host.Stack.Capture(2, 3);

        Assert.Equal(StackExit.Decision, host.Stack.AdvanceToEmptyStackDecision(root));

        Assert.Equal([2, 3, 1, 10], host.Executed.Select(frame => frame.Payload));
        Assert.Equal(host.Executed[2].Id, host.Executed[0].CauseId);
    }

    /// <summary>Aborted capture must not let the current response or its root resolve.</summary>
    [Fact]
    public void Advance_BudgetRunsOutInResponse_StopsBeforePassingOrResolving()
    {
        var host = new Host(0)
        {
            Policy = (stack, seat) =>
            {
                stack.Commit(seat, 2);
                stack.Capture(1, 3);
                return !stack.Stopped;
            },
        };

        int root = host.Stack.Commit(0, 1);
        Assert.Equal(StackExit.Stopped, host.Stack.AdvanceToEmptyStackDecision(root));
        Assert.Empty(host.Executed);
        Assert.Single(host.Priority);
        Assert.Equal(2, host.Done.Count);
        Assert.All(host.Done, item => Assert.Equal(StackOutcome.Stopped, item.Result));
        Assert.Equal("Trigger limit", host.Stack.StopReason);
    }

    /// <summary>Nonconvergent state checks cannot consume unbounded time even without triggers.</summary>
    [Fact]
    public void Advance_StateActionsNeverStabilize_StopsIncomplete()
    {
        var host = new Host { Apply = _ => true };
        int root = host.Stack.Commit(0, 1);
        Assert.Equal(StackExit.Stopped, host.Stack.AdvanceToEmptyStackDecision(root));
        Assert.Empty(host.Executed);
        Assert.Equal("Checkpoint limit", host.Stack.StopReason);
        Assert.Equal(StackOutcome.Stopped, host.Stack.Outcome(root));
    }

    /// <summary>Repeated actions use a different limit from triggered abilities.</summary>
    [Fact]
    public void Advance_ResponsesContinueWithoutTriggers_StopsIncomplete()
    {
        var host = new Host
        {
            Policy = (stack, seat) => stack.Commit(seat, 2) > 0,
        };
        int root = host.Stack.Commit(0, 1);
        Assert.Equal(StackExit.Stopped, host.Stack.AdvanceToEmptyStackDecision(root));
        Assert.Empty(host.Executed);
        Assert.Equal("Action limit", host.Stack.StopReason);
        Assert.Equal(StackOutcome.Stopped, host.Stack.Outcome(root));
    }

    private sealed class Host : IGoldfishStackHost<int>
    {
        internal readonly List<StackFrame<int>> Executed = [];
        internal readonly List<(StackFrame<int> Frame, StackOutcome Result)> Done = [];
        internal readonly List<int> Priority = [];
        internal readonly HashSet<int> Dead = [];
        internal readonly GoldfishStack<int> Stack;

        internal Host(int limit = GoldfishTriggerQueue.Limit)
        {
            Stack = new(this, [1, 0, 2], limit);
            Stack.BeginTurn(0);
        }

        internal Func<GoldfishStack<int>, int, bool>? Policy { get; init; }
        internal Func<GoldfishStack<int>, StackFrame<int>, StackOutcome>? Effect { get; set; }
        internal Func<StackFrame<int>, int>? Order { get; set; }
        internal Func<GoldfishStack<int>, bool>? Apply { get; init; }
        internal Func<bool>? GameOver { get; set; }

        public bool IsAlive(int seat) => !Dead.Contains(seat);
        public bool Finished => GameOver?.Invoke() == true;
        public bool ApplyStateBasedActions() => Apply?.Invoke(Stack) == true;
        public int PlacementOrder(StackFrame<int> frame) => Order?.Invoke(frame) ?? 0;
        public bool Respond(int seat)
        {
            Priority.Add(seat);
            return Policy?.Invoke(Stack, seat) == true;
        }

        public StackOutcome Resolve(StackFrame<int> frame)
        {
            Executed.Add(frame);
            return Effect?.Invoke(Stack, frame) ?? StackOutcome.Resolved;
        }

        public void Completed(StackFrame<int> frame, StackOutcome outcome) => Done.Add((frame, outcome));
    }
}
