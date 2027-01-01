namespace DeckFlow.Core.Goldfish;

/// <summary>Commits real hand discards and publishes their per-card and per-batch events.</summary>
internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasDiscardEvents;

    internal bool HasDiscardMana { get; }
    internal int DiscardManaActivations { get; private set; }

    internal bool CanActivateDiscardMana(Permanent source, GoldfishCard.Effect ability, ReadOnlySpan<int> unavailable) =>
        !Driver.Finished && ability.Kind == GoldfishCard.EffectKind.DiscardMana && ability.Amount > 0
        && ability.DiscardManaColor != GoldfishCard.ManaColor.None && !source.Removed && source.IsActive(ability)
        && (!ability.ActivationTaps || (!source.Tapped && Ready(source) && !unavailable.Contains(source.Id)));

    /// <summary>Commits one live mana ability. Discard triggers wait until the mana is available.</summary>
    internal bool ActivateDiscardMana(Permanent source, GoldfishCard.Effect ability, int id,
        ReadOnlySpan<int> unavailable = default, GoldfishCard.Cost? reserve = null)
    {
        if (!Board.Contains(source) || !source.Card.Effects.Contains(ability) || !Hand.Contains(id)
            || !CanActivateDiscardMana(source, ability, unavailable))
        {
            return false;
        }
        if (ability.DiscardManaSeed is { } seed && !Mana.Pay(seed, reserve: reserve, unavailable: unavailable, reserved: new(source)))
        {
            return false;
        }
        if (ability.ActivationTaps)
        {
            Tap(source);
        }

        Hand.Remove(id);
        RecordGraveyardCard(id);
        DiscardManaActivations++;
        Mana.Float(new GoldfishCard.Mana(ability.DiscardManaColor, ability.Amount));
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

    /// <summary>Asks the driver to discard from opposing hands and resolves the resulting listeners.</summary>
    internal void MakeOpponentsDiscard(int count)
    {
        Driver.DiscardFromOpponents(count);
        ResolveTriggers();
    }
}
