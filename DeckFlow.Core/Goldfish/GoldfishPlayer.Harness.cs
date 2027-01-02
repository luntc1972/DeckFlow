using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal Permanent? ChooseBlinkTarget(Permanent source)
    {
        // The optional choice skips tokens, commanders and unsupported Aura reattachment.
        Permanent? fallback = null;
        foreach (var target in Board)
        {
            if (target.Id < CommanderCount || target.Card.Types.HasFlag(CardType.Aura) || !LegalBlinkTarget(source, target))
            {
                continue;
            }
            if (target.Creature)
            {
                return target;
            }
            fallback ??= target;
        }
        return fallback;
    }

    internal bool LegalBlinkTarget(Permanent source, Permanent target) =>
        target != source && !target.Land && !target.Removed && Board.Contains(target)
        && (target.Creature ? GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, target)
            : GoldfishCounterEngineCards.CanTargetForCounter(source, target));

    internal void BlinkOtherPermanent(Permanent source, Permanent target)
    {
        if (!LegalBlinkTarget(source, target))
        {
            return;
        }

        using var deferred = _triggers!.DeferUntilRuleCompletes();
        RemoveFromBoard(target);
        if (target.Id >= 0)
        {
            ResolvePlacement(target.Id, queueEntryEffects: true);
        }
    }

    internal bool ReturnCreatureCard(GraveyardTarget target)
    {
        if (!IsCurrentGraveyardTarget(target) || !Card(target.CardId).IsCreature || !TakeFromGraveyard(target.CardId))
        {
            return false;
        }
        ResolvePlacement(target.CardId, queueEntryEffects: true);
        return true;
    }
}
