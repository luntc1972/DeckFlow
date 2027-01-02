using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishPlayer;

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
    internal SoloHost? Solo => _solo;

    internal readonly record struct SoloSpell(int Id, GoldfishCard Card, bool Free = false, int Charge = 0,
        TableRemoval.Target Target = default, Permanent? Mode = null, GraveyardTarget? Reanimation = null,
        int? PlayerTarget = null, bool RemovalMode = false, int SweepX = 0, int Protects = 0, bool Offered = false);

    internal enum SoloKind { Trigger, Spell, SyntheticCounter, LandFetch }
    internal readonly record struct SoloItem(SoloKind Kind, int Index, Permanent? Fetch = null);

    internal sealed class SoloHost : IGoldfishStackHost<SoloItem>
    {
        private readonly GoldfishGame _game;
        private readonly GoldfishTriggerQueue _queue;
        private readonly GoldfishStack<SoloItem> _stack;
        private readonly List<SoloSpell> _spells = [];
        private int _protecting;
        private bool _fetchWaiting;
        internal bool Busy { get; private set; }

        internal SoloHost(GoldfishGame game, GoldfishTriggerQueue queue)
        {
            _game = game;
            _queue = queue;
            _stack = new(this, [0, 1], triggerLimit: int.MaxValue);
        }

        internal void ExhaustBudget() => _game.StackStopReason ??= "Trigger limit";

        internal void BeginTurn() => _stack.BeginTurn(0);

        internal void ReserveDrawCosts(GoldfishPlayer payer, ref GoldfishPlayer.DrawCosts costs)
        {
            for (int index = _stack.Depth - 1; index >= 0; index--)
            {
                var item = _stack.FrameAt(index).Payload;
                if (item.Kind == SoloKind.Trigger)
                {
                    ReserveEntry(_queue._paths[item.Index], payer, ref costs);
                }
                else if (item.Kind == SoloKind.Spell && _spells[item.Index] is { Target.IsModal: false, RemovalMode: false } spell)
                {
                    costs.AddResolution(spell.Card);
                }
            }
        }

        internal void Drain()
        {
            if (_queue._pending.Count == 0)
            {
                return;
            }

            CaptureWaiting();
            Advance(0);
        }

        private void Advance(int root)
        {
            Busy = true;
            var exit = _stack.AdvanceToEmptyStackDecision(root);
            if (exit == StackExit.Stopped)
            {
                _game.StackStopReason = _stack.StopReason;
            }
            Busy = false;
            _spells.Clear();
            _queue._paths.Clear();
            if (_fetchWaiting && exit == StackExit.Decision)
            {
                _fetchWaiting = false;
                _game.Player!.ActivateFetchLands();
            }
        }

        // Defer selection too. Later instructions can change life, tap status and library contents.
        internal void DeferLandFetch() => _fetchWaiting = true;

        internal bool ActivateLandFetch(Permanent source)
        {
            Busy = true;
            CaptureWaiting();
            int id = _stack.Commit(0, new(SoloKind.LandFetch, 0, source));
            if (id != 0)
            {
                _game.Player!.PayLandFetch(source);
                CaptureWaiting(id);
            }
            Advance(id);
            return id != 0 && _stack.Outcome(id) == StackOutcome.Resolved;
        }

        private void CaptureWaiting(int? cause = null)
        {
            while (_queue._pending.TryDequeue(out var entry))
            {
                if (_stack.Capture(0, new(SoloKind.Trigger, _queue._paths.Count), cause).Id == 0)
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
        internal bool Cast(SoloSpell spell, bool fromTop = false, Permanent? historicPermission = null,
            Cost? reserve = null, GraveyardCastCost? graveyardCost = null, int? selectedX = null, Permanent? ritualVictim = null)
        {
            bool nested = Busy;
            Busy = true;
            var player = _game.Player!;
            CaptureWaiting();
            int index = _spells.Count;
            int id = _stack.Commit(0, new(SoloKind.Spell, index));
            if (id == 0)
            {
                if (!nested)
                {
                    Advance(0);
                }
                return false;
            }

            // A real answer is cast once. An abstract attempt creates no card or cast event.
            spell = spell with { Protects = _protecting, Offered = spell.Offered || _protecting != 0 };
            _protecting = 0;
            _spells.Add(spell);
            if (fromTop)
            {
                player.TakeTopForPlay(historicPermission);
            }
            int x = player.TakeFromOrigin(spell.Id, reserve, graveyardCost: graveyardCost, modeTarget: spell.Mode,
                reanimation: spell.Reanimation, playerTarget: spell.PlayerTarget, selectedX: selectedX, ritualVictim: ritualVictim,
                interaction: spell.Target, announced: spell.Card, free: spell.Free);
            _spells[index] = spell with { SweepX = x };
            CaptureWaiting(id);

            if (nested)
            {
                return true;
            }
            Advance(id);
            return _stack.Outcome(id) == StackOutcome.Resolved;
        }

        public bool Respond(int seat)
        {
            if (_stack.Depth == 0)
            {
                return false;
            }
            var top = _stack.FrameAt(_stack.Depth - 1);
            int index = top.Payload.Index;
            if (seat == 1 && top.Payload.Kind == SoloKind.Spell && _spells[index] is { Offered: false } spell)
            {
                _spells[index] = spell with { Offered = true };
                if (_game.TryRivalCounter(spell.Card, _game.Player!.IsCommander(spell.Id), syntheticFrame: true))
                {
                    return _stack.Commit(1, new(SoloKind.SyntheticCounter, top.Id)) != 0;
                }
            }
            if (seat == 0 && top.Payload.Kind == SoloKind.SyntheticCounter && _asked != top.Id)
            {
                _asked = _protecting = top.Id;
                bool answered = _game.Player!.Protect(Answer.Counterspell, defendingSpell: true);
                _protecting = 0;
                return answered;
            }
            return false;
        }

        private int _asked;

        private StackOutcome ResolveSpell(SoloItem item)
        {
            if (item.Kind == SoloKind.SyntheticCounter)
            {
                if (!_stack.Counter(item.Index))
                {
                    return StackOutcome.AllTargetsIllegal;
                }
                _game.RecordRivalCounter();
                return StackOutcome.Resolved;
            }

            var spell = _spells[item.Index];
            var player = _game.Player!;
            // An abstract removal answer has no rival permanent. Its chosen mode still suppresses the fallback.
            if ((!spell.RemovalMode && (spell.Target.IsModal ? !spell.Target.IsLegal : !player.LegalSpellTarget(spell.Card, spell.Mode)))
                || !player.LegalPlayerTarget(spell.Card, spell.PlayerTarget)
                || !player.LegalReanimationTarget(spell.Card, spell.Reanimation))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (spell.Protects != 0 && !_stack.Counter(spell.Protects))
            {
                return StackOutcome.AllTargetsIllegal;
            }
            if (!spell.RemovalMode)
            {
                spell.Target.Resolve();
            }
            player.Resolve(spell.Id, free: spell.Free, charge: spell.Charge, modeTarget: spell.Mode, sweepX: spell.SweepX,
                reanimation: spell.Reanimation, playerTarget: spell.PlayerTarget,
                removalMode: spell.RemovalMode || spell.Target.IsModal, announced: spell.Card);
            return StackOutcome.Resolved;
        }

        // Keep the pilot's first listener on top within a simultaneous batch.
        public int PlacementOrder(StackFrame<SoloItem> frame) => -frame.Id;

        private int _lastResolved;

        public StackOutcome Resolve(StackFrame<SoloItem> frame)
        {
            if (frame.Payload.Kind == SoloKind.LandFetch)
            {
                _game.Player!.ResolveLandFetch(frame.Payload.Fetch!);
                CaptureWaiting();
                return StackOutcome.Resolved;
            }
            if (frame.Payload.Kind != SoloKind.Trigger)
            {
                var result = ResolveSpell(frame.Payload);
                CaptureWaiting();
                return result;
            }
            _queue._path = frame.Payload.Index;
            ResolveEntry(_queue._paths[frame.Payload.Index]);
            _lastResolved = frame.Id;
            _queue._path = -1;
            CaptureWaiting();
            return StackOutcome.Resolved;
        }

        public void Completed(StackFrame<SoloItem> frame, StackOutcome outcome)
        {
            if (frame.Payload.Kind == SoloKind.Spell && outcome is StackOutcome.Countered or StackOutcome.AllTargetsIllegal)
            {
                TableGame.FinishAnsweredSpell(_game.Player!, _spells[frame.Payload.Index].Id);
            }
            if (frame.Payload.Kind == SoloKind.Trigger && outcome != StackOutcome.Resolved && _lastResolved != frame.Id)
            {
                Abandon(_queue._paths[frame.Payload.Index]);
            }
        }
    }
}
