using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Tracks Altar of the Brood entries and supports bounded replay of their mill effects.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasAltarEntryEvents;
    private int _manualAltarMillDepth;

    /// <summary>Delimits temporary suppression of native Altar triggers during an engine replay.</summary>
    internal readonly struct AltarMillScope : IDisposable
    {
        private readonly GoldfishPlayer? _player;

        /// <summary>Captures the player whose Altar entries are being replayed.</summary>
        internal AltarMillScope(GoldfishPlayer player)
        {
            _player = player;
            player._manualAltarMillDepth++;
        }

        /// <summary>Resume ordinary Altar entry events after the shortcut.</summary>
        public void Dispose()
        {
            if (_player is not null)
            {
                _player._manualAltarMillDepth--;
            }
        }
    }

    // Proven shortcuts already record their mills, including which combo produced them.
    /// <summary>Opens a scope for replaying an already accounted-for Altar sequence.</summary>
    internal AltarMillScope ReplayAltarMill(bool mill) => mill && _hasAltarEntryEvents ? new AltarMillScope(this) : default;

    /// <summary>Queues Altar mill for another permanent entering under the pilot's control.</summary>
    private bool QueueAltarEntries(Permanent? entrant, int count = 1)
    {
        if (!_hasAltarEntryEvents || _manualAltarMillDepth > 0 || count == 0)
        {
            return false;
        }

        QueueTrigger(Trigger.OtherPermanentEnters, entrant, amount: count, skipSource: entrant);
        return true;
    }

    /// <summary>Queues one Altar entry for each newly created resource token.</summary>
    private bool QueueAltarTokenEntries(ReadOnlySpan<int> counts)
    {
        if (!_hasAltarEntryEvents || _manualAltarMillDepth > 0)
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
