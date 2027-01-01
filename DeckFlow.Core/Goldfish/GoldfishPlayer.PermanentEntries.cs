using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks permanent entries and supports bounded replay of their mill effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasOtherPermanentEntryEvents;
    private int _manualEntryMillDepth;
    internal bool StackEntryMill { get; private set; }

    /// <summary>Tracks triggered or manually simulated entries during a combo.</summary>
    internal readonly struct EntryMillScope : IDisposable
    {
        private readonly GoldfishPlayer? _player;
        private readonly bool _previous;

        /// <summary>Captures the player whose permanent entries are being replayed.</summary>
        internal EntryMillScope(GoldfishPlayer player, bool stackTokens)
        {
            _player = player;
            _previous = player.StackEntryMill;
            player.StackEntryMill = stackTokens;
            if (!stackTokens)
            {
                player._manualEntryMillDepth++;
            }
        }

        /// <summary>Resume ordinary entry events after the shortcut.</summary>
        public void Dispose()
        {
            if (_player is not null)
            {
                if (!_player.StackEntryMill)
                {
                    _player._manualEntryMillDepth--;
                }
                _player.StackEntryMill = _previous;
            }
        }
    }

    /// <summary>Use actual entry triggers for token effects on the stack and manual accounting for shortcuts.</summary>
    internal EntryMillScope ReplayEntryMill(bool mill, bool stackTokens = false) =>
        mill && _hasOtherPermanentEntryEvents ? new EntryMillScope(this, stackTokens) : default;

    /// <summary>Queues opponent mill for another permanent entering under the pilot's control.</summary>
    private bool QueuePermanentEntries(Permanent? entrant, int count = 1)
    {
        // Creature batches already queue once per trigger in QueueCreatureEntered.
        // Scale only individual noncreature entries and batches of pooled artifacts here.
        if (_models.HasAdditionalEntryTriggers && entrant is not { Creature: true })
        {
            count = (int)Math.Min(int.MaxValue, (long)count * EntryTriggerCount(entrant));
        }

        bool queued = false;
        if (_models.HasCreatureOrArtifactEntry && entrant is null or { Creature: true } or { Artifact: true })
        {
            // Resource tokens are artifacts. An artifact creature still causes only one event.
            int entries = Math.Min(count, _triggers?.RemainingTriggers ?? 0);
            for (int i = 0; i < entries; i++)
            {
                QueueTrigger(Trigger.CreatureOrArtifactEnters, entrant);
                queued = true;
            }
        }
        if (!_hasOtherPermanentEntryEvents || _manualEntryMillDepth > 0 || count == 0)
        {
            return queued;
        }

        QueueTrigger(Trigger.OtherPermanentEnters, entrant, amount: count, skipSource: entrant);
        return true;
    }

    /// <summary>Queues one entry trigger for each newly created resource token.</summary>
    private bool QueueResourceEntries(ReadOnlySpan<int> counts)
    {
        if ((!_hasOtherPermanentEntryEvents || _manualEntryMillDepth > 0) && !_models.HasCreatureOrArtifactEntry)
        {
            return false;
        }

        long total = 0;
        foreach (int count in counts)
        {
            total += count;
        }

        return QueuePermanentEntries(null, (int)Math.Min(total, int.MaxValue));
    }
}
