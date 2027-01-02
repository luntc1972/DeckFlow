namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishTriggerQueue
{
    private readonly SoloHost? _solo;

    internal GoldfishTriggerQueue(GoldfishGame game)
        : this()
    {
        _solo = new SoloHost(game, this);
    }

    // Abstract rivals have no permanents or triggered abilities. Only our pilot places
    // triggers. The existing solo event budget includes events without listeners.
    private sealed class SoloHost : IGoldfishStackHost<int>
    {
        private readonly GoldfishGame _game;
        private readonly GoldfishTriggerQueue _queue;
        private readonly GoldfishStack<int> _stack;

        internal SoloHost(GoldfishGame game, GoldfishTriggerQueue queue)
        {
            _game = game;
            _queue = queue;
            _stack = new(this, [0], triggerLimit: int.MaxValue);
        }

        internal void ExhaustBudget() => _game.StackStopReason ??= "Trigger limit";

        internal void BeginTurn() => _stack.BeginTurn(0);

        internal void ReserveDrawCosts(GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
        {
            for (int index = _stack.Depth - 1; index >= 0; index--)
            {
                ReserveEntry(_queue._paths[_stack.FrameAt(index).Payload], payer, ref costs);
            }
        }

        internal void Drain()
        {
            if (_queue._pending.Count == 0)
            {
                return;
            }

            CaptureWaiting();
            if (_stack.AdvanceToEmptyStackDecision(0) == StackExit.Stopped)
            {
                _game.StackStopReason = _stack.StopReason;
            }
            _queue._paths.Clear();
        }

        private void CaptureWaiting()
        {
            while (_queue._pending.TryDequeue(out var entry))
            {
                if (_stack.Capture(0, _queue._paths.Count).Id == 0)
                {
                    Abandon(entry);
                    continue;
                }
                _queue._paths.Add(entry);
            }
        }

        public bool IsAlive(int seat) => true;
        public bool Finished => _game.Finished;
        public bool ApplyStateBasedActions() => false;
        public bool Respond(int seat) => false;

        // Keep the pilot's first listener on top within a simultaneous batch.
        public int PlacementOrder(StackFrame<int> frame) => -frame.Id;

        private int _lastResolved;

        public StackOutcome Resolve(StackFrame<int> frame)
        {
            _queue._path = frame.Payload;
            ResolveEntry(_queue._paths[frame.Payload]);
            _lastResolved = frame.Id;
            _queue._path = -1;
            CaptureWaiting();
            return StackOutcome.Resolved;
        }

        public void Completed(StackFrame<int> frame, StackOutcome outcome)
        {
            if (outcome != StackOutcome.Resolved && _lastResolved != frame.Id)
            {
                Abandon(_queue._paths[frame.Payload]);
            }
        }
    }
}
