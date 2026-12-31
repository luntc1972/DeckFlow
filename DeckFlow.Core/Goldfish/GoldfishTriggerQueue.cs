namespace DeckFlow.Core.Goldfish;

/// <summary>Queues and resolves simulator triggers within the current turn's event budget.</summary>
internal sealed class GoldfishTriggerQueue(bool shared = false, Action? afterDrain = null)
{
    internal const int Limit = 1_000;
    /// <summary>Stores a pending effect, its source and controller, and the details of the triggering event.</summary>
    private readonly record struct Entry(
        GoldfishPlayer Controller, GoldfishPlayer.Permanent Source, int EffectIndex, GoldfishPlayer.Permanent? Subject, int Amount,
        int Parent, int? CasterPosition);

    private readonly Queue<Entry> _pending = new();
    private Queue<Entry>? _deferredCasts;
    private Queue<Entry>? _opponentEvent;
    private bool _resolveAfterOpponentEvent;
    private int _castDepth;

    /// <summary>Opens a scope that defers opposing reactions through the current cast sequence.</summary>
    internal CastScope DeferCastTriggers()
    {
        _castDepth++;
        return new CastScope(this);
    }

    /// <summary>Owns the lifetime of one deferred-cast scope.</summary>
    internal readonly struct CastScope(GoldfishTriggerQueue? queue) : IDisposable
    {
        /// <summary>Releases opponent cast triggers at the end of the outer cast sequence.</summary>
        public void Dispose() => queue?.FinishCast();
    }

    /// <summary>Releases deferred reactions after the outermost cast scope ends.</summary>
    private void FinishCast()
    {
        if (--_castDepth != 0 || _deferredCasts is not { Count: > 0 })
        {
            return;
        }

        while (_deferredCasts.TryDequeue(out Entry entry))
        {
            _pending.Enqueue(entry);
        }

        Resolve();
    }
    private readonly List<Entry> _paths = new();
    private int _path = -1;
    private int _used;

    internal bool HasRoom => _used < Limit;
    internal bool IsResolving => _path >= 0;

    /// <summary>Whether a table rule is resolving within the current trigger path.</summary>
    internal bool IsResolvingOpponentEvent { get; private set; }

    /// <summary>Resets the trigger budget at the beginning of a turn.</summary>
    internal void BeginTurn() => _used = 0;

    /// <summary>Checks the trigger budget and accounts for an event in solo simulation.</summary>
    internal bool BeginEvent()
    {
        if (!HasRoom)
        {
            return false;
        }

        // One-deck mode budgets events, including events with no listeners.
        if (!shared)
        {
            _used++;
        }

        return true;
    }

    /// <summary>Each supported Niv draw cycle consumes a library card. Only the direct pair can repeat.</summary>
    private bool IsRevenantDrawCycle(int path, GoldfishPlayer.Permanent source, int index)
    {
        Entry parent = _paths[_path];
        if (parent.Parent != path || parent.Controller != _paths[path].Controller)
        {
            return false;
        }

        var previous = parent.Source.Card.Effects[parent.EffectIndex];
        var current = source.Card.Effects[index];
        bool previousDrain = previous.RequiresDescendEight || (parent.Source.Card.Name == "Sheoldred, the Apocalypse"
            && previous.Trigger == GoldfishCard.Trigger.CardDrawn && previous.Kind == GoldfishCard.EffectKind.LifeGain);
        bool currentDrain = current.RequiresDescendEight || (source.Card.Name == "Sheoldred, the Apocalypse"
            && current.Trigger == GoldfishCard.Trigger.CardDrawn && current.Kind == GoldfishCard.EffectKind.LifeGain);
        return (previousDrain && current.Kind == GoldfishCard.EffectKind.DrawWithGainedLife)
            || (currentDrain && previous.Kind == GoldfishCard.EffectKind.DrawWithGainedLife);
    }

    /// <summary>Schedules an effect unless the current trigger path would repeat it.</summary>
    internal void Enqueue(GoldfishPlayer controller, GoldfishPlayer.Permanent source, int index, GoldfishPlayer.Permanent? subject, int amount,
        int? casterPosition = null)
    {
        if (shared && !HasRoom)
        {
            return;
        }

        for (int path = _path; path >= 0;)
        {
            Entry ancestor = _paths[path];
            if (source == ancestor.Source && index == ancestor.EffectIndex)
            {
                if (IsRevenantDrawCycle(path, source, index))
                {
                    break;
                }

                return;
            }

            path = ancestor.Parent;
        }

        if (_opponentEvent is not null)
        {
            _opponentEvent.Enqueue(new Entry(controller, source, index, subject, amount, _path, casterPosition));
        }
        else if (casterPosition is not null && _castDepth > 0)
        {
            // Why: A cast can queue reactions before its payment, answers and combo step have settled.
            (_deferredCasts ??= new()).Enqueue(new Entry(controller, source, index, subject, amount, -1, casterPosition));
        }
        else
        {
            _pending.Enqueue(new Entry(controller, source, index, subject, amount, _path, casterPosition));
        }
        if (shared)
        {
            _used++;
        }
    }

    /// <summary>Resolves this table event at its card-model position in the current trigger path.</summary>
    internal void ResolveOpponentEvent(GoldfishPlayer controller, GoldfishCard.Trigger trigger, int opponentPosition)
    {
        if (controller.Driver.LivingOpponents == 0)
        {
            return;
        }

        // Other queued effects keep their position, including reactions deferred until a cast settles.
        Queue<Entry> reactions = new();
        _opponentEvent = reactions;
        controller.QueueTrigger(trigger, casterPosition: opponentPosition);
        _opponentEvent = null;

        int previousPath = _path;
        bool wasResolvingOpponentEvent = IsResolvingOpponentEvent;
        IsResolvingOpponentEvent = true;
        // The last opponent can lose before the table records its winner.
        while (!controller.Driver.Finished && controller.Driver.LivingOpponents > 0 && reactions.TryDequeue(out Entry entry))
        {
            ApplyEntry(entry);
        }

        _path = previousPath;
        IsResolvingOpponentEvent = wasResolvingOpponentEvent;
        if (!wasResolvingOpponentEvent && _resolveAfterOpponentEvent)
        {
            // Life gain and token creation can request the same queue drain as their native models.
            _resolveAfterOpponentEvent = false;
            Resolve();
        }
    }

    /// <summary>Drains queued effects without recursively starting another resolution pass.</summary>
    internal void Resolve()
    {
        if (_path >= 0)
        {
            if (IsResolvingOpponentEvent)
            {
                _resolveAfterOpponentEvent = true;
            }

            return;
        }

        while (_pending.TryDequeue(out Entry entry))
        {
            if (entry.Controller.Driver.Finished)
            {
                continue;
            }

            ApplyEntry(entry);
        }

        _path = -1;
        _paths.Clear();
        afterDrain?.Invoke();
    }

    /// <summary>Resolves one effect with its ancestry available to events it creates.</summary>
    private void ApplyEntry(Entry entry)
    {
        _path = _paths.Count;
        _paths.Add(entry);
        GoldfishEffects.ApplyEffect(entry.Controller, entry.Source.Card.Effects[entry.EffectIndex], entry.Source,
            entry.Amount, entry.CasterPosition, entry.Subject);
    }
}
