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

    /// <summary>Queues listeners for permanents entering under the pilot's control.</summary>
    private bool QueuePermanentEntries(Permanent? entrant, int count = 1, int? physicalEntries = null)
    {
        if (_models.HasTurnEvents && entrant is not null)
        {
            PlaneswalkerEntered |= entrant.Planeswalker;
            RecordCounterPlacement(entrant, entrant.LoyaltyCounters);
        }


        int entrants = physicalEntries ?? count;
        // Creature batches already queue once per trigger in QueueCreatureEntered.
        // Scale only individual noncreature entries and batches of pooled artifacts here.
        if (_models.HasAdditionalEntryTriggers && entrant is not { Creature: true })
        {
            count = (int)Math.Min(int.MaxValue, (long)count * EntryTriggerCount(entrant));
        }

        bool queued = _models.HasArtifactEntryRules && (entrant is null || entrant.Artifact)
            && QueueArtifactEntries(count, entrants);
        if (_models.HasLegendaryEntryEvents && entrant is not null
            && (entrant.Card.IsLegendary || entrant.Card.Effects.Any(effect => effect.Trigger == Trigger.SelfOrOtherNontokenLegendaryEnters)))
        {
            int entries = Math.Min(count, _triggers?.RemainingTriggers ?? 0);
            for (int i = 0; i < entries; i++)
            {
                QueueTrigger(Trigger.SelfOrOtherNontokenLegendaryEnters, entrant, physicalEntries: i < entrants ? 1 : 0);
                queued = true;
            }
        }
        if (_models.HasCreatureOrArtifactEntry && entrant is null or { Creature: true } or { Artifact: true })
        {
            // Resource tokens are artifacts. An artifact creature still causes only one event.
            int entries = Math.Min(count, _triggers?.RemainingTriggers ?? 0);
            for (int i = 0; i < entries; i++)
            {
                QueueTrigger(Trigger.CreatureOrArtifactEnters, entrant, physicalEntries: i < entrants ? 1 : 0);
                queued = true;
            }
        }
        if (!_hasOtherPermanentEntryEvents || _manualEntryMillDepth > 0 || count == 0)
        {
            return queued;
        }

        QueueTrigger(Trigger.OtherPermanentEnters, entrant, amount: count, skipSource: entrant, physicalEntries: entrants);
        return true;
    }

    private bool QueueArtifactEntries(int count, int entrants)
    {
        int entries = Math.Min(count, _triggers?.RemainingTriggers ?? 0);
        bool queued = false;
        foreach (var source in Board)
        {
            if (source.Land || source.Removed || source.Card.Rules.Count == 0)
            {
                continue;
            }
            for (int i = 0; i < source.Card.Rules.Count; i++)
            {
                var rule = source.Card.Rules[i];
                if (rule.When != GoldfishRuleEvent.ArtifactEnters || source.Charge < rule.MinimumCharge)
                {
                    continue;
                }
                long repetitions = entries + (long)entrants * AdditionalTriggers(source);
                for (int j = 0; j < repetitions && _triggers!.RemainingTriggers > 0; j++)
                {
                    _triggers.EnqueueRule(this, source, i);
                    queued = true;
                }
            }
        }
        return queued;
    }

    /// <summary>Queues one entry trigger for each newly created resource token.</summary>
    private bool QueueResourceEntries(ReadOnlySpan<int> counts)
    {
        if ((!_hasOtherPermanentEntryEvents || _manualEntryMillDepth > 0)
            && !_models.HasCreatureOrArtifactEntry && !_models.HasArtifactEntryRules)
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
