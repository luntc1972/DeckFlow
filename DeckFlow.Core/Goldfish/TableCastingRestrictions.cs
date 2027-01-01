using CardType = DeckFlow.Core.Goldfish.GoldfishCard.CardType;
using static DeckFlow.Core.Goldfish.GoldfishCastingRestrictions;

namespace DeckFlow.Core.Goldfish;

/// <summary>Enforces casting restrictions from permanents controlled by players still in the game.</summary>
internal sealed partial class TableGame
{
    /// <summary>Requires every active restriction to allow the proposed cast from its source zone.</summary>
    private bool MayCastUnderTableRules(Seat caster, GoldfishCard spell, bool fromHand,
        Projection earlier, ReadOnlySpan<int> resolved)
    {
        foreach (Seat controller in Seats)
        {
            if (controller.Loss is not null)
            {
                continue;
            }

            foreach (GoldfishPlayer.Permanent piece in controller.Player.Board)
            {
                if (piece.Removed || earlier.Sacrificed?.Contains(piece) == true)
                {
                    continue;
                }

                var restrictions = piece.Card.CastingRestrictions;
                for (int i = 0; i < restrictions.Count; i++)
                {
                    if (!SatisfiesCastingRule(restrictions[i], controller, caster, spell, fromHand, earlier))
                    {
                        return false;
                    }
                }
            }
        }

        // Earlier combo permanents will also impose their restrictions if this line resolves.
        foreach (int id in resolved)
        {
            var source = caster.Player.Card(id);
            if (!source.IsPermanent)
            {
                continue;
            }
            foreach (var rule in source.CastingRestrictions)
            {
                if (!SatisfiesCastingRule(rule, caster, caster, spell, fromHand, earlier))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>Applies one restriction using the caster’s turn counts, spell types and relation to the controller.</summary>
    private bool SatisfiesCastingRule(Rule rule, Seat controller, Seat caster, GoldfishCard spell, bool fromHand,
        Projection earlier) => rule.When switch
        {
            Kind.LimitPerTurn => rule.Filter switch
            {
                Spell.Noncreature => spell.IsCreature || caster.Player.NoncreatureSpellsCastThisTurn + earlier.Noncreature < rule.Limit,
                Spell.Nonartifact => (spell.Types & CardType.Artifact) != 0 || caster.Player.NonartifactSpellsCastThisTurn + earlier.Nonartifact < rule.Limit,
                _ => caster.Player.SpellsCastThisTurn + earlier.Total < rule.Limit,
            },
            Kind.OpponentsFromHand => controller == caster || fromHand,
            Kind.OpponentsDuringYourTurn => controller != _active || controller == caster,
            _ => throw new InvalidOperationException("Unknown casting restriction."),
        };
}
