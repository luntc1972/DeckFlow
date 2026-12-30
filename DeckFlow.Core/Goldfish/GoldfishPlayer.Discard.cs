namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasDiscardEvents;

    internal bool HasSkirgeMana { get; }
    internal bool HasBogWitchMana { get; }
    internal bool HasDiscardMana => HasSkirgeMana || HasBogWitchMana;
    internal int DiscardManaActivations { get; private set; }

    internal bool ActivateDiscardMana(int id, int amount)
    {
        if (!Hand.Remove(id))
        {
            return false;
        }

        DiscardManaActivations++;
        Mana.Float(new GoldfishCard.Mana(GoldfishCard.ManaColor.Black, amount));
        Driver.CardsDiscarded(this, 1);
        ResolveTriggers();
        return true;
    }

    internal int RemoveDiscardedCards(int count)
    {
        int discarded = Math.Min(count, Hand.Count);
        for (int i = 0; i < discarded; i++)
        {
            Policy.Discard();
        }

        return discarded;
    }

    internal void DiscardCards(int count)
    {
        int discarded = RemoveDiscardedCards(count);
        if (discarded > 0)
        {
            Driver.CardsDiscarded(this, discarded);
            ResolveTriggers();
        }
    }

    internal void DiscardCard(int id)
    {
        if (Hand.Remove(id))
        {
            Driver.CardsDiscarded(this, 1);
            ResolveTriggers();
        }
    }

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

    internal void MakeOpponentsDiscard(int count)
    {
        Driver.DiscardFromOpponents(count);
        ResolveTriggers();
    }
}
