using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Creates artifact creature tokens whose power and toughness follow the current board.</summary>
internal sealed partial class GoldfishPlayer
{
    private void MakeScalingToken(GoldfishScalingToken token)
    {
        var card = token.Card;
        var additions = CreatureBatchAdditions();
        var creature = new Permanent(card, -1, Driver.Turn, false, false, card.Power, Driver.OwnTurns)
        {
            ScalingController = this,
        };
        Board.Add(creature);
        CreatureTokenEntered(creature, additions);
    }

    private int ScalingTokenBonus(GoldfishScalingToken token)
    {
        // ArtifactCount includes pooled resource tokens. An artifact creature contributes at most once.
        bool artifacts = token.Counts(CardType.Artifact);
        int total = artifacts ? ArtifactCount : 0;
        if (token.Counts(CardType.Creature))
        {
            total += Board.Count(p => !p.Removed && p.Creature && (!artifacts || !p.Artifact));
        }
        return total;
    }
}
