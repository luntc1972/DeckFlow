namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishTriggerQueue(bool shared = false, Action? afterDrain = null)
{
    internal const int Limit = 1_000;
    private readonly record struct Entry(
        GoldfishPlayer Controller, GoldfishPlayer.Permanent Source, int EffectIndex, GoldfishPlayer.Permanent? Subject, int Amount,
        int Parent, int? CasterPosition);

    private readonly Queue<Entry> _pending = new();
    private Queue<Entry>? _deferredCasts;
    private int _castDepth;

    internal CastScope DeferCastTriggers()
    {
        _castDepth++;
        return new CastScope(this);
    }

    internal readonly struct CastScope(GoldfishTriggerQueue? queue) : IDisposable
    {
        /// <summary>Releases opponent cast triggers at the end of the outer cast sequence.</summary>
        public void Dispose() => queue?.FinishCast();
    }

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

    internal void BeginTurn() => _used = 0;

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
