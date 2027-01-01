namespace DeckFlow.Core.Goldfish;

/// <summary>Commits real hand discards and publishes their per-card and per-batch events.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasDiscardEvents;

    internal bool HasSkirgeMana { get; }
    internal bool HasBogWitchMana { get; }
    internal bool HasDiscardMana => HasSkirgeMana || HasBogWitchMana;
    internal int DiscardManaActivations { get; private set; }

    /// <summary>Discards a real hand card, adds the produced mana, and resolves discard triggers.</summary>
    internal bool ActivateDiscardMana(int id, int amount)
    {
        if (!Hand.Remove(id))
        {
            return false;
        }

        RecordGraveyardCard(id);
        DiscardManaActivations++;
        Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Black, amount));
        Driver.CardsDiscarded(this, 1);
        ResolveTriggers();
        return true;
    }

    /// <summary>Removes the cards selected for one discard batch and reports the actual count.</summary>
    internal int RemoveDiscardedCards(int count)
    {
        int discarded = Math.Min(count, Hand.Count);
        for (int i = 0; i < discarded; i++)
        {
            RecordGraveyardCard(Policy.Discard(), endOfBatch: i == discarded - 1);
        }

        return discarded;
    }

    /// <summary>Discards the requested cards together and resolves their queued listeners.</summary>
    internal void DiscardCards(int count)
    {
        int discarded = RemoveDiscardedCards(count);
        if (discarded > 0)
        {
            Driver.CardsDiscarded(this, discarded);
            ResolveTriggers();
        }
    }

    /// <summary>Discards a specified hand card when present and resolves its listeners.</summary>
    internal void DiscardCard(int id)
    {
        if (Hand.Remove(id))
        {
            RecordGraveyardCard(id);
            Driver.CardsDiscarded(this, 1);
            ResolveTriggers();
        }
    }

    /// <summary>Queues the listener's applicable per-card and per-player batch triggers.</summary>
    internal void QueueDiscardTriggers(int count, bool own)
    {
        if (!_hasDiscardEvents)
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            if (own)
            {
                QueueTrigger(GoldfishCard.Trigger.OwnCardDiscarded);
            }

            QueueTrigger(GoldfishCard.Trigger.AnyCardDiscarded);
        }

        QueueTrigger(GoldfishCard.Trigger.DiscardBatch);
    }

    /// <summary>Forecasts losses and draws from one discard batch and its individual cards.</summary>
    internal GoldfishCastForecast.Events ForecastDiscard(int count, bool own, int additionalCasts = 0, bool countDraws = false,
        TableRemoval.Interaction swept = default, bool rivalOwnDiscard = false)
    {
        if (!_hasDiscardEvents || count <= 0)
        {
            return default;
        }

        var perCard = ForecastQueuedEvent(GoldfishCard.Trigger.AnyCardDiscarded, own, additionalCasts, countDraws, swept);
        if (own || rivalOwnDiscard)
        {
            perCard += ForecastQueuedEvent(GoldfishCard.Trigger.OwnCardDiscarded, own, additionalCasts, countDraws, swept);
        }

        return count * perCard + ForecastQueuedEvent(GoldfishCard.Trigger.DiscardBatch, own, additionalCasts, countDraws, swept);
    }

    /// <summary>Asks the driver to discard from opposing hands and resolves the resulting listeners.</summary>
    internal void MakeOpponentsDiscard(int count)
    {
        Driver.DiscardFromOpponents(count);
        ResolveTriggers();
    }
}
