using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks Altar of the Brood entries and supports bounded replay of their mill effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasAltarEntryEvents;
    private int _manualAltarMillDepth;
    internal bool StackAltarCombo { get; private set; }

    /// <summary>Tracks native or manually simulated Altar entries during a combo.</summary>
    internal readonly struct AltarMillScope : IDisposable
    {
        private readonly GoldfishPlayer? _player;
        private readonly bool _previous;

        /// <summary>Captures the player whose Altar entries are being replayed.</summary>
        internal AltarMillScope(GoldfishPlayer player, bool stackTokens)
        {
            _player = player;
            _previous = player.StackAltarCombo;
            player.StackAltarCombo = stackTokens;
            if (!stackTokens)
            {
                player._manualAltarMillDepth++;
            }
        }

        /// <summary>Resume ordinary Altar entry events after the shortcut.</summary>
        public void Dispose()
        {
            if (_player is not null)
            {
                if (!_player.StackAltarCombo)
                {
                    _player._manualAltarMillDepth--;
                }
                _player.StackAltarCombo = _previous;
            }
        }
    }

    /// <summary>Use actual entry triggers for token effects on the stack and manual accounting for shortcuts.</summary>
    internal AltarMillScope ReplayAltarMill(bool mill, bool stackTokens = false) =>
        mill && _hasAltarEntryEvents ? new AltarMillScope(this, stackTokens) : default;

    /// <summary>Queues Altar mill for another permanent entering under the pilot's control.</summary>
    private bool QueueAltarEntries(Permanent? entrant, int count = 1)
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
        if (!_hasAltarEntryEvents || _manualAltarMillDepth > 0 || count == 0)
        {
            return queued;
        }

        QueueTrigger(Trigger.OtherPermanentEnters, entrant, amount: count, skipSource: entrant);
        return true;
    }

    /// <summary>Queues one Altar entry for each newly created resource token.</summary>
    private bool QueueAltarTokenEntries(ReadOnlySpan<int> counts)
    {
        if ((!_hasAltarEntryEvents || _manualAltarMillDepth > 0) && !_models.HasCreatureOrArtifactEntry)
        {
            return false;
        }

        long total = 0;
        foreach (int count in counts)
        {
            total += count;
        }

        return QueueAltarEntries(null, (int)Math.Min(total, int.MaxValue));
    }
}
