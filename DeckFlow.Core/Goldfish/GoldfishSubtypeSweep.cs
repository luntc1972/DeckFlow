using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A choice between destroying creatures of a subtype and its complement.</summary>
internal sealed record GoldfishSubtypeSweep(string Subtype)
{
    internal bool Matches(GoldfishCard card, string frontOracle) =>
        card.IsInstantOrSorcerySpell
        && frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .SequenceEqual(["Choose one —", $"• Destroy all {Subtype} creatures.", $"• Destroy all non-{Subtype} creatures."]);

    internal bool CanDestroy(GoldfishPlayer player, GoldfishPlayer.Permanent piece, bool exclude)
    {
        if (piece.Removed || !piece.Creature || piece.Card.IsCreatureType(Subtype) == exclude
            || TableProtection.IsIndestructible(player, piece))
        {
            return false;
        }
        foreach (var effect in piece.Card.Effects)
        {
            if (effect.Kind == EffectKind.CombatIndestructible && piece.IsActive(effect))
            {
                return false;
            }
        }
        return true;
    }
}
