namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _ownInstantSorceryCasts;

    internal void ResolveCoinTransform(Permanent source, int damage)
    {
        if (!_inOwnTurn)
        {
            return;
        }
        if (!(_script?.CoinFlip?.Invoke() ?? (PolicyRandom.Next(2) == 0)))
        {
            Driver.DamageSelf(damage);
            return;
        }
        if (source.Removed || source.Id < 0 || source.Card.ReturnedPlaneswalker is not { } back || !Board.Contains(source))
        {
            return;
        }

        // Pending flips still refer to this object. Returning the same card creates a new permanent.
        RemoveFromBoard(source, returningTransformed: true);
        var returned = new Permanent(back, source.Id, Driver.Turn, false, false, 0, Driver.OwnTurns)
        {
            LoyaltyCounters = (back.StartingLoyalty ?? 0) + _ownInstantSorceryCasts,
        };
        Board.Add(returned);
        int entryCount = EntryTriggerCount(returned);
        if (QueuePermanentEntries(returned))
        {
            ResolveTriggers();
        }
        CommanderEnteredOrAttacked(returned, entryCount);
    }
}
