namespace DeckFlow.Core.Goldfish;

/// <summary>Records what happened to one committed spell or ability.</summary>
internal enum StackOutcome : byte
{
    Pending,
    Resolved,
    Countered,
    AllTargetsIllegal,
    RemovedWithPlayer,
    GameEnded,
    Stopped,
    ReturnedToHand,
}

/// <summary>Indicates where the turn driver should resume after processing priority.</summary>
internal enum StackExit
{
    Decision,
    AllPassed,
    ActiveDeparted,
    Finished,
    Stopped,
}

/// <summary>Identifies one occurrence of a spell or ability, independent of its source.</summary>
internal readonly record struct StackFrame<T>(int Id, int Controller, T Payload, int CauseId) where T : struct;

/// <summary>Provides the game state, choices and effects behind the priority loop.</summary>
internal interface IGoldfishStackHost<T> where T : struct
{
    bool IsAlive(int seat);
    bool Finished { get; }

    /// <summary>Applies one simultaneous wave. True requests another state check.</summary>
    bool ApplyStateBasedActions();

    /// <summary>Commits an action for this seat or returns false to pass.</summary>
    bool Respond(int seat);

    /// <summary>Orders waiting triggers for a single controller, bottom first.</summary>
    int PlacementOrder(StackFrame<T> frame);

    /// <summary>Choose mandatory targets after state checks and ordering. False removes just this trigger.</summary>
    bool PrepareTrigger(StackFrame<T> frame, out T payload)
    {
        payload = frame.Payload;
        return true;
    }

    StackOutcome Resolve(StackFrame<T> frame);
    void Completed(StackFrame<T> frame, StackOutcome outcome);
}

/// <summary>Owns priority and pending triggers for one scripted game.</summary>
internal sealed class GoldfishStack<T> where T : struct
{
    internal const int DefaultActionLimit = 4_096;
    private readonly int _actionLimit;
    private const int FrameLimit = 4_096;
    private const int CheckpointLimit = 16_384;
    private readonly IGoldfishStackHost<T> _host;
    private readonly int[] _order;
    private readonly int _triggerLimit;
    private readonly List<StackFrame<T>> _stack = [];
    private readonly List<StackFrame<T>> _pending = [];
    private readonly List<StackOutcome> _outcomes = [StackOutcome.Pending];
    private readonly List<Placement> _placements = [];
    private int _activeIndex;
    private int _triggers;
    internal int RemainingTriggers => _triggerLimit - _triggers;
    private int _actions;
    private int _checks;
    private int _causeId;
    private int _resolvingId;
    private bool _advancing;

    private readonly record struct Placement(StackFrame<T> Frame, int Rank);

    internal GoldfishStack(IGoldfishStackHost<T> host, int[] order, int triggerLimit = GoldfishTriggerQueue.Limit,
        int actionLimit = DefaultActionLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(triggerLimit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(actionLimit);
        _actionLimit = actionLimit;
        if (order.Length == 0 || order.Distinct().Count() != order.Length)
        {
            throw new ArgumentException("Expected a nonempty turn order with distinct seats.", nameof(order));
        }
        _host = host;
        _order = (int[])order.Clone();
        _triggerLimit = triggerLimit;
    }

    internal bool HasPending => _pending.Count != 0;

    // An ordinary cleanup has no priority. If expiry alone causes a state-based
    // action, the normal priority loop completes the remaining waves and triggers.
    internal bool CleanupNeedsPriority() => Stopped || HasPending || _host.ApplyStateBasedActions();
    internal StackFrame<T> FrameAt(int index) => _stack[index];
    internal int Depth => _stack.Count;
    internal int TopId => Depth == 0 ? 0 : _stack[^1].Id;
    internal string? StopReason { get; private set; }
    internal bool Stopped => StopReason is not null;

    internal void BeginTurn(int active)
    {
        if (_advancing || Depth != 0 || _pending.Count != 0 || Stopped)
        {
            throw new InvalidOperationException("Cannot start a turn with unfinished stack work.");
        }
        _activeIndex = SeatIndex(active);
        _triggers = _actions = _checks = _causeId = 0;
    }

    /// <summary>Registers an accepted cast. The caller publishes resulting events before advancing.</summary>
    internal int Commit(int controller, T payload)
    {
        if (Stopped || ++_actions > _actionLimit || !HasRoom())
        {
            StopReason ??= "Action limit";
            return 0;
        }

        var frame = Create(controller, payload, _resolvingId == 0 ? TopId : _resolvingId);
        _stack.Add(frame);
        // A cast inside an effect does not own later instructions of that effect.
        // Its cast listeners pass the returned ID explicitly while publishing.
        if (_resolvingId == 0)
        {
            _causeId = frame.Id;
        }
        return frame.Id;
    }

    /// <summary>Reserves one reaction at observation time, before any of the listeners can resolve.</summary>
    internal (int Id, int CauseId) Capture(int controller, T payload, int? causeId = null)
    {
        if (Stopped || ++_triggers > _triggerLimit || !HasRoom())
        {
            StopReason ??= "Trigger limit";
            return default;
        }
        var frame = Create(controller, payload, causeId ?? _causeId);
        _pending.Add(frame);
        return (frame.Id, frame.CauseId);
    }

    private bool HasRoom()
    {
        if (Depth + _pending.Count < FrameLimit)
        {
            return true;
        }
        StopReason = "Frame limit";
        return false;
    }

    private StackFrame<T> Create(int controller, T payload, int cause)
    {
        var frame = new StackFrame<T>(_outcomes.Count, controller, payload, cause);
        _outcomes.Add(StackOutcome.Pending);
        return frame;
    }

    internal StackOutcome Outcome(int id) => _outcomes[id];

    internal bool TryGet(int id, out StackFrame<T> frame)
    {
        int index = Find(id);
        frame = index >= 0 ? _stack[index] : default;
        return index >= 0;
    }

    private int Find(int id)
    {
        for (int i = Depth - 1; i >= 0; i--)
        {
            if (_stack[i].Id == id)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>A second answer to a spell already removed cannot succeed.</summary>
    internal bool Counter(int id) => RemoveSpell(id, false);

    internal bool RemoveSpell(int id, bool returnToHand)
    {
        int index = Find(id);
        if (index < 0)
        {
            return false;
        }
        Remove(_stack, index, returnToHand ? StackOutcome.ReturnedToHand : StackOutcome.Countered);
        return true;
    }

    private void Remove(List<StackFrame<T>> frames, int index, StackOutcome outcome)
    {
        var frame = frames[index];
        frames.RemoveAt(index);
        Complete(frame, outcome);
    }

    private void Complete(StackFrame<T> frame, StackOutcome outcome)
    {
        _outcomes[frame.Id] = outcome;
        _host.Completed(frame, outcome);
    }

    /// <summary>Runs to a pilot decision or a terminal exit. Only the outer driver may advance.</summary>
    internal StackExit AdvanceToEmptyStackDecision(int rootId)
    {
        int priority = TryGet(rootId, out var root) ? SeatIndex(root.Controller) : _activeIndex;
        return Advance(priority, false);
    }

    /// <summary>Resumes after the active pilot passes on an empty stack.</summary>
    internal StackExit AdvanceAfterPass()
    {
        if (Depth != 0 || _pending.Count != 0)
        {
            throw new InvalidOperationException("The pilot can only yield here at an empty-stack decision.");
        }
        return Advance(Next(_activeIndex), true);
    }

    /// <summary>Offers every seat priority on an empty stack as well as after each resolution.</summary>
    internal StackExit PassTurnStep(bool resumeMain = false) =>
        Advance(_activeIndex, false, offerEmptyStack: true, resumeMain: resumeMain);

    private StackExit Advance(int priority, bool pilotPassed, bool offerEmptyStack = false, bool resumeMain = false)
    {
        if (_advancing)
        {
            throw new InvalidOperationException("Actions and effects must return to the outer priority loop.");
        }
        _advancing = true;
        try
        {
            int passes = pilotPassed ? 1 : 0;
            while (true)
            {
                Settle();
                if (Stopped || _host.Finished)
                {
                    var outcome = Stopped ? StackOutcome.Stopped : StackOutcome.GameEnded;
                    Clear(_stack, outcome);
                    Clear(_pending, outcome);
                    return Stopped ? StackExit.Stopped : StackExit.Finished;
                }

                int live = 0;
                foreach (int seat in _order)
                {
                    if (_host.IsAlive(seat))
                    {
                        live++;
                    }
                }
                bool activeAlive = _host.IsAlive(_order[_activeIndex]);
                if (!offerEmptyStack && Depth == 0 && passes == 0 && priority == _activeIndex && activeAlive)
                {
                    return StackExit.Decision;
                }

                while (passes < live)
                {
                    int seat = _order[priority];
                    if (_host.IsAlive(seat))
                    {
                        // Exhausting a limit can reject a response. That is not a pass.
                        if (_host.Respond(seat) || Stopped)
                        {
                            passes = 0;
                            break;
                        }
                        passes++;
                    }
                    priority = Next(priority);
                }

                if (passes < live)
                {
                    // The player who committed an action retains priority after the checkpoint.
                    continue;
                }
                if (Depth == 0)
                {
                    return activeAlive ? StackExit.AllPassed : StackExit.ActiveDeparted;
                }
                ResolveTop();
                // An earlier pass cannot bind the active player once a response has resolved.
                if (resumeMain)
                {
                    offerEmptyStack = false;
                }
                passes = 0;
                priority = _activeIndex;
            }
        }
        finally
        {
            _advancing = false;
            _causeId = 0;
        }
    }

    private int SeatIndex(int seat)
    {
        int index = Array.IndexOf(_order, seat);
        return index >= 0 ? index : throw new ArgumentOutOfRangeException(nameof(seat));
    }

    private int Next(int index) => (index + 1) % _order.Length;

    private void ResolveTop()
    {
        var frame = _stack[^1];
        _stack.RemoveAt(Depth - 1);
        _resolvingId = _causeId = frame.Id;
        StackOutcome result = _host.Resolve(frame);
        _resolvingId = 0;
        _causeId = frame.Id;
        Complete(frame, Stopped ? StackOutcome.Stopped : result);
    }

    private void Settle()
    {
        while (!Stopped)
        {
            if (++_checks > CheckpointLimit)
            {
                StopReason = "Checkpoint limit";
                return;
            }

            bool changed = !_host.Finished && _host.ApplyStateBasedActions();
            RemoveDeparted(_stack);
            RemoveDeparted(_pending);
            if (_host.Finished || Stopped)
            {
                return;
            }
            if (changed)
            {
                continue;
            }
            if (_pending.Count == 0)
            {
                return;
            }

            PlaceBatch();
        }
    }

    private void RemoveDeparted(List<StackFrame<T>> frames)
    {
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            if (!_host.IsAlive(frames[i].Controller))
            {
                Remove(frames, i, StackOutcome.RemovedWithPlayer);
            }
        }
    }

    private void PlaceBatch()
    {
        // New observations made while placing this batch wait for the next checkpoint.
        int count = _pending.Count;
        int index = _activeIndex;
        do
        {
            _placements.Clear();
            for (int i = 0; i < count; i++)
            {
                var frame = _pending[i];
                if (frame.Controller == _order[index])
                {
                    _placements.Add(new(frame, _host.PlacementOrder(frame)));
                }
            }
            _placements.Sort(static (a, b) =>
            {
                int rank = a.Rank.CompareTo(b.Rank);
                return rank != 0 ? rank : a.Frame.Id.CompareTo(b.Frame.Id);
            });
            foreach (var placement in _placements)
            {
                var frame = placement.Frame;
                if (_host.PrepareTrigger(frame, out var payload))
                {
                    _stack.Add(frame with { Payload = payload });
                }
                else
                {
                    Complete(frame, StackOutcome.AllTargetsIllegal);
                }
            }
            index = Next(index);
        } while (index != _activeIndex);

        _placements.Clear();
        _pending.RemoveRange(0, count);
    }

    private void Clear(List<StackFrame<T>> frames, StackOutcome outcome)
    {
        while (frames.Count > 0)
        {
            Remove(frames, frames.Count - 1, outcome);
        }
    }
}
