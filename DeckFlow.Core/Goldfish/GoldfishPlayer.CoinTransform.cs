namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal void ResolveCoinTransform(Permanent source, GoldfishCoinFlip flip)
    {
        bool won = _script?.CoinFlip?.Invoke() ?? (PolicyRandom.Next(2) == 0);
        var outcome = won ? flip.Win : flip.Lose;
        switch (outcome.Kind)
        {
            case GoldfishFlipAction.DamageSelf:
                Driver.DamageSelf(outcome.Count);
                return;
            case GoldfishFlipAction.GainLife:
                GainLife(outcome.Count);
                return;
            case GoldfishFlipAction.ReturnTransformed:
                break;
            default:
                return;
        }
        if (source.Removed || source.Id < 0 || source.Card.ReturnedPlaneswalker is not { } back || !Board.Contains(source))
        {
            return;
        }

        // Pending flips still refer to this object. Returning the same card creates a new permanent.
        RemoveFromBoard(source, returningTransformed: true);
        int spells = flip.BonusFor switch
        {
            GoldfishCard.Trigger.SpellCast => SpellsCastThisTurn,
            GoldfishCard.Trigger.NoncreatureCast => NoncreatureSpellsCastThisTurn,
            _ => _instantSorceryCastsThisTurn,
        };
        var returned = new Permanent(back, source.Id, Driver.Turn, false, false, 0, Driver.OwnTurns)
        {
            LoyaltyCounters = (back.StartingLoyalty ?? 0) + flip.BonusCount * spells,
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
