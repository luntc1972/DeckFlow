using Ability = DeckFlow.Core.Goldfish.GoldfishStackPilot.ModelAbility;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private void TriggerTransformation(Permanent source, Ability ability, int bonus = 0)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
        {
            pilot.CaptureTransformation(this, source, ability, bonus);
        }
        else
        {
            ResolveTransformation(source, ability, bonus);
        }
    }

    internal void ResolveTransformation(Permanent source, Ability ability, int bonus)
    {
        if (ability == Ability.TransformBonus)
        {
            // Once triggered, the bonus is independent of the transformed permanent.
            foreach (Permanent other in Board)
            {
                if (!other.Removed && other != source && other.Creature && other.Card.IsLegendary)
                {
                    other.TemporaryPower += bonus;
                    other.TemporaryToughness += bonus;
                    other.TemporaryTrample = true;
                }
            }
            return;
        }
        if (source.Removed || !Board.Contains(source))
        {
            return;
        }
        if (ability == Ability.UpkeepTransform)
        {
            if (source.TransformedOnAttack)
            {
                source.SetFace(null);
            }
            return;
        }
        if (source.Card.AttackTransform is { BackFace: { } back } transform
            && Mana.Pay(transform.Cost, reserve: Policy.TableReserve()) && !Driver.Finished && !source.Removed && Board.Contains(source))
        {
            source.SetFace(back);
            TriggerTransformation(source, Ability.TransformBonus, transform.Bonus);
        }
    }
}
