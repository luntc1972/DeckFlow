using CardType = DeckFlow.Core.Goldfish.GoldfishCard.CardType;
using Rule = DeckFlow.Core.Goldfish.GoldfishCastingRestrictions.Rule;

namespace DeckFlow.Core.Goldfish;

/// <summary>Enforces casting restrictions from permanents controlled by players still in the game.</summary>
internal sealed partial class TableGame
{
    /// <summary>Requires every active restriction to allow the proposed cast from its source zone.</summary>
    private bool MayCastUnderTableRules(Seat caster, GoldfishCard spell, bool fromHand,
        (int Spells, int Noncreature, int Nonartifact) earlier, ReadOnlySpan<GoldfishPlayer.Permanent> sacrificed)
    {
        foreach (Seat controller in Seats)
        {
            if (controller.Loss is not null)
            {
                continue;
            }

            foreach (GoldfishPlayer.Permanent piece in controller.Player.Board)
            {
                if (!piece.Removed && piece.Card.CastingRestriction != Rule.None
                    && !GoldfishPlayer.WasSacrificed(piece, sacrificed)
                    && !SatisfiesCastingRule(piece.Card.CastingRestriction, controller, caster, spell, fromHand, earlier))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Applies one restriction using the caster’s turn counts, spell types and relation to the controller.</summary>
    private bool SatisfiesCastingRule(Rule rule, Seat controller, Seat caster, GoldfishCard spell, bool fromHand,
        (int Spells, int Noncreature, int Nonartifact) earlier) => rule switch
        {
            Rule.OneSpell => caster.Player.SpellsCastThisTurn + earlier.Spells == 0,
            Rule.OneNoncreature => spell.IsCreature || caster.Player.NoncreatureSpellsCastThisTurn + earlier.Noncreature == 0,
            Rule.OneNonartifact => spell.Types.HasFlag(CardType.Artifact)
                || caster.Player.NonartifactSpellsCastThisTurn + earlier.Nonartifact == 0,
            Rule.OpponentsFromHand => controller == caster || fromHand,
            Rule.OpponentsDuringYourTurn or Rule.OpponentsSpellsAndAbilitiesDuringYourTurn => controller != _active || controller == caster,
            _ => true,
        };
}
