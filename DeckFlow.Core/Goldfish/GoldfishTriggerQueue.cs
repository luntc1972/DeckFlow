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
                return;
            }

            path = ancestor.Parent;
        }

        if (casterPosition is not null && _castDepth > 0)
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

    /// <summary>Drains queued effects without recursively starting another resolution pass.</summary>
    internal void Resolve()
    {
        if (_path >= 0)
        {
            return;
        }

        while (_pending.TryDequeue(out Entry entry))
        {
            if (entry.Controller.Driver.Finished)
            {
                continue;
            }

            _path = _paths.Count;
            _paths.Add(entry);
            GoldfishEffects.ApplyEffect(entry.Controller, entry.Source.Card.Effects[entry.EffectIndex], entry.Source,
                entry.Amount, entry.CasterPosition, entry.Subject);
        }

        _path = -1;
        _paths.Clear();
        afterDrain?.Invoke();
    }
}
