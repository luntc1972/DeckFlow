using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool HasChargeOutput => _models.HasChargeOutput;

    internal bool HasTurnHexproof(Permanent target)
    {
        if (!_models.HasTurnHexproof || !_inOwnTurn || target.Removed)
        {
            return false;
        }
        foreach (var source in Board)
        {
            if (!source.Removed && (target == source || target.Creature)
                && Grants(source, EffectKind.HexproofDuringYourTurn))
            {
                return true;
            }
        }
        return false;
    }

    internal static bool Grants(Permanent source, EffectKind kind)
    {
        foreach (Effect effect in source.Card.Effects)
        {
            if (effect.Kind == kind && source.IsActive(effect))
            {
                return true;
            }
        }
        return false;
    }
}
