using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal bool QueueArtifactCombatGrants(Permanent attacker, int damage)
    {
        if (!_models.HasArtifactCombatGrant || !attacker.Artifact || !attacker.Creature || damage <= 0)
        {
            return false;
        }
        QueueTrigger(Trigger.ArtifactCreatureCombatDamage, attacker);
        return true;
    }

    private void CastByReturningCreature()
    {
        if (!_inOwnTurn || Graveyard.Count == 0 || Driver.Finished || Policy.PassOnOptionalActions)
        {
            return;
        }
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack } seat && !stack.PrepareActivation(seat))
        {
            return;
        }
        if (Driver.Finished || Policy.PassOnOptionalActions)
        {
            return;
        }

        // Returning a creature is a cost, so a token or a creature with shroud is legal.
        var creature = Board.Where(piece => piece.Creature && !piece.Removed)
            .MinBy(piece => piece.Card.ManaValue);
        if (creature is null)
        {
            return;
        }
        int id = Graveyard.FirstOrDefault(slot => Card(slot).Effects.Any(effect => effect.Kind == EffectKind.BeamMeUp)
            && MayCast(slot), -1);
        if (id >= 0)
        {
            Cast(id, graveyardCost: new GraveyardCastCost(CurrentGraveyardTarget(id), ReturnCreature: creature));
        }
    }

    private bool PayByReturningCreature(int id, Permanent creature)
    {
        var ability = Card(id).Effects.FirstOrDefault(effect => effect.Kind == EffectKind.BeamMeUp);
        if (ability?.PrintedMana is not { } alternate)
        {
            return false;
        }
        var cost = CostToPay(id, out int additional, out _, alternativeCost: alternate);
        return Mana.Pay(cost, additional, reserve: Policy.TableReserve(), reserved: new(null, KeepInPlay: creature, LeavesAfterPayment: true),
            effectLife: GoldfishPolicy.LifeLoss(this, id));
    }
}
