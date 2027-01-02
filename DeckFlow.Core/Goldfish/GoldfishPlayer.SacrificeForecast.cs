using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // Death triggers are above the ritual on the stack. Their creatures can pay the NEXT spell's
    // cost, never the spell for which the dying creature was sacrificed.
    internal int ForecastDeathTokens(Permanent victim, HashSet<Permanent>? alreadyGone)
    {
        int count = 0;
        foreach (Permanent source in Board)
        {
            if (source.Removed || source.Land || alreadyGone?.Contains(source) == true)
            {
                continue;
            }
            foreach (var effect in source.Card.Effects)
            {
                if (effect is { Amount: > 0, Approximation: null, Kind: EffectKind.Afterlife or EffectKind.Tokens }
                    && MatchesQueuedEffect(source, effect, Trigger.CreatureDies, victim))
                {
                    count += effect.Amount;
                }
            }
        }
        return count;
    }
}
