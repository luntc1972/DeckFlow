namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishTriggerQueue(bool shared = false, Action? afterDrain = null)
{
    internal const int Limit = 1_000;
    private readonly record struct Entry(
        GoldfishPlayer Controller, GoldfishPlayer.Permanent Source, int EffectIndex, GoldfishPlayer.Permanent? Subject, int Amount, int Parent);

    private readonly Queue<Entry> _pending = new();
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

    internal void Enqueue(GoldfishPlayer controller, GoldfishPlayer.Permanent source, int index, GoldfishPlayer.Permanent? subject, int amount)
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

        _pending.Enqueue(new Entry(controller, source, index, subject, amount, _path));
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
            GoldfishEffects.ApplyEffect(entry.Controller, entry.Source.Card.Effects[entry.EffectIndex], entry.Source, entry.Amount);
        }

        _path = -1;
        _paths.Clear();
        afterDrain?.Invoke();
    }
}
