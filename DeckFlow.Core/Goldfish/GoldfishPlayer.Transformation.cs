using Ability = DeckFlow.Core.Goldfish.GoldfishStackPilot.ModelAbility;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private void TriggerTransformation(Permanent source, Ability ability)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
        {
            pilot.CaptureTransformation(this, source, ability);
        }
        else if (SoloTriggers is { } queue)
        {
            queue.EnqueueTransformation(this, source, ability);
        }
        else
        {
            ResolveTransformation(source, ability);
        }
    }

    internal void ResolveTransformation(Permanent source, Ability ability)
    {
        if (ability == Ability.TransformBonus)
        {
            // The original face retains the grant even if the source changed zones before resolution.
            if (source.AttackGrant is { } grant)
            {
                GrantUntilEndOfTurn(source, grant);
            }
            return;
        }
        if (source.Removed || !Board.Contains(source))
        {
            return;
        }
        if (ability == Ability.UpkeepTransform)
        {
            if (source.TransformedOnAttack && !source.RemainsTransformed)
            {
                source.SetFace(null);
            }
            return;
        }
        if (source.Card.AttackTransform is { BackFace: { } back } transform
            && Mana.Pay(transform.Cost, reserve: Policy.TableReserve()) && !Driver.Finished && !source.Removed && Board.Contains(source))
        {
            source.SetFace(back, permanent: !transform.ReturnAtUpkeep);
            if (transform.Grant is not null)
            {
                TriggerTransformation(source, Ability.TransformBonus);
            }
        }
    }

    private void GrantUntilEndOfTurn(Permanent source, GoldfishCreatureGrant grant)
    {
        foreach (var other in Board)
        {
            if (other.Removed || other == source || !other.Creature || (grant.LegendaryOnly && !other.Card.IsLegendary))
            {
                continue;
            }
            other.TemporaryPower += grant.Bonus;
            other.TemporaryToughness += grant.Bonus;
            other.TemporaryTrample |= grant.Keywords.HasFlag(GoldfishTemporaryKeyword.Trample);
            other.TemporaryDoubleStrike |= grant.Keywords.HasFlag(GoldfishTemporaryKeyword.DoubleStrike);
            other.TemporaryHaste |= grant.Keywords.HasFlag(GoldfishTemporaryKeyword.Haste);
            other.TemporaryHexproof |= grant.Keywords.HasFlag(GoldfishTemporaryKeyword.Hexproof);
            other.TemporaryIndestructible |= grant.Keywords.HasFlag(GoldfishTemporaryKeyword.Indestructible);
        }
    }
}
