using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasAltarEntryEvents;
    private int _manualAltarMillDepth;

    internal readonly struct AltarMillScope : IDisposable
    {
        private readonly GoldfishPlayer? _player;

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
    internal AltarMillScope ReplayAltarMill(bool mill) => mill && _hasAltarEntryEvents ? new AltarMillScope(this) : default;

    private bool QueueAltarEntries(Permanent? entrant, int count = 1)
    {
        if (!_hasAltarEntryEvents || _manualAltarMillDepth > 0 || count == 0)
        {
            return false;
        }

        QueueTrigger(Trigger.OtherPermanentEnters, entrant, amount: count, skipSource: entrant);
        return true;
    }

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
