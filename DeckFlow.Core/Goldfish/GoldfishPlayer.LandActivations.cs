namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // An ability on the stack retains its original target even if another card becomes a better choice.
    internal sealed record LandActivationChoice(Permanent Source, GoldfishLandActivation Ability, Permanent? Helper,
        GraveyardTarget? Graveyard, Permanent? Target = null)
    {
        internal bool PreserveSource { get; init; }
    }

    private void OfferLandActivation(Permanent land, GoldfishLandActivation ability)
    {
        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack } controller
            && (!stack.PrepareActivation(controller) || land.Removed || land.Tapped || Policy.PassOnOptionalActions))
        {
            return;
        }
        // The pilot wants a ready attacker. The ability itself has no tap or timing restriction.
        if (ability.Animation is not null && (AfterCombat || land.Tapped || land.Creature || !ReadyAsCreature(land)))
        {
            return;
        }

        GraveyardTarget? target = null;
        if (ability.Action == GoldfishLandAction.GraveyardToTop)
        {
            target = ChooseGraveyardTarget(card => (card.Types & ability.GraveyardType) != 0);
            if (target is null)
            {
                return;
            }
        }

        var choice = new LandActivationChoice(land, ability, null, target) { PreserveSource = true };
        if (ability.Target != GoldfishLandTarget.None)
        {
            var permanent = ChooseLandTarget(land, ability);
            if (permanent is null)
            {
                return;
            }
            choice = choice with { Target = permanent };
        }
        if (ability.TapCreature)
        {
            // Another creature may pay the tap cost even if summoning sick. Preserve mana-producing helpers when needed.
            var helper = Board.Find(piece => piece.Creature && !piece.Removed && !piece.Tapped && piece != land && piece != choice.Target
                && PayLandActivation(choice with { Helper = piece }, spend: false));
            if (helper is null)
            {
                return;
            }
            choice = choice with { Helper = helper };
        }

        if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot } seat)
        {
            pilot.ActivateLandAbility(seat, choice);
        }
        else if (PayLandActivation(choice, spend: true))
        {
            ResolveLandActivation(choice);
        }
    }

    // These are pilot preferences. Tapped status and combat readiness are not target restrictions.
    private Permanent? ChooseLandTarget(Permanent source, GoldfishLandActivation ability)
    {
        if (ability.Action == GoldfishLandAction.Untap)
        {
            // The source may legally untap itself, but spending mana to do so makes no progress.
            return Board.Find(piece => piece != source && piece.Tapped && CanTargetFromLand(source, ability, piece));
        }
        if (AfterCombat)
        {
            return null;
        }

        return Board.Where(piece => piece != source && !piece.Tapped && Ready(piece)
                && (ability.Action != GoldfishLandAction.CantBeBlocked || !piece.TemporaryUnblockable)
                && CanTargetFromLand(source, ability, piece))
            .MaxBy(piece => GoldfishEffects.Power(this, piece));
    }

    private static bool CanTargetFromLand(Permanent source, GoldfishLandActivation ability, Permanent piece)
    {
        bool eligible = ability.Target switch
        {
            GoldfishLandTarget.Creature => piece.Creature,
            GoldfishLandTarget.LegendaryCreature => piece.Creature && piece.Card.IsLegendary,
            GoldfishLandTarget.LegendaryPermanent => piece.Card.IsLegendary,
            _ => false,
        };
        return eligible && !piece.Removed && GoldfishCounterEngineCards.CanTargetForCounter(source, piece);
    }

    private bool HasValidLandTarget(LandActivationChoice choice) =>
        choice.Target is { } target && Board.Contains(target) && CanTargetFromLand(choice.Source, choice.Ability, target);

    /// <summary>Checks all activation conditions and excludes both tap costs when finding a mana payment.</summary>
    internal bool PayLandActivation(LandActivationChoice choice, bool spend)
    {
        var (source, ability, helper, _, target) = choice;
        if (Driver.Finished || !source.Land || source.Removed || !Board.Contains(source)
            || (ability.TapSource && (source.Tapped || !Ready(source)))
            || source.Card.LandActivation != ability
            || (ability.RequiresLegendaryCreature && !Board.Exists(piece => !piece.Removed && piece.Creature && piece.Card.IsLegendary))
            || ability.TapCreature != (helper is not null)
            || (helper is not null && (helper == source || !helper.Creature || helper.Removed || helper.Tapped || !Board.Contains(helper)))
            || (ability.Target != GoldfishLandTarget.None && !HasValidLandTarget(choice))
            || (ability.Action == GoldfishLandAction.GraveyardToTop && !LandTargetAvailable(choice)))
        {
            return false;
        }

        // Do not spend the prospective attacker's tap ability to pay for its combat bonus.
        var reserved = new GoldfishMana.ReservedPermanents(ability.TapSource || choice.PreserveSource ? source : null,
            helper, ability.Action == GoldfishLandAction.Untap ? null : target);
        if (!Mana.Pay(ability.Cost, spend: spend, reserve: Policy.TableReserve(), reserved: reserved))
        {
            return false;
        }

        if (spend)
        {
            if (ability.TapSource)
            {
                Tap(source);
            }
            if (helper is not null)
            {
                Tap(helper);
            }
        }
        return true;
    }

    private bool LandTargetAvailable(LandActivationChoice choice) =>
        choice.Graveyard is { } target && IsCurrentGraveyardTarget(target)
        && (Card(target.CardId).Types & choice.Ability.GraveyardType) != 0;

    /// <summary>Rechecks the original target, leaving activation-only conditions and costs settled.</summary>
    internal bool ResolveLandActivation(LandActivationChoice choice)
    {
        var ability = choice.Ability;
        if (ability.Target != GoldfishLandTarget.None && !HasValidLandTarget(choice))
        {
            return false;
        }

        switch (ability.Action)
        {
            case GoldfishLandAction.Animate:
                // This does not target. A land that left play is no longer the same object.
                if (!choice.Source.Removed && Board.Contains(choice.Source))
                {
                    choice.Source.AnimateLand(ability.Animation!, ability.Power, ability.Toughness);
                }
                break;
            case GoldfishLandAction.Untap:
                choice.Target!.Tapped = false;
                break;
            case GoldfishLandAction.CantBeBlocked:
                choice.Target!.TemporaryUnblockable = true;
                break;
            case GoldfishLandAction.Pump:
                choice.Target!.TemporaryPower += ability.Power;
                choice.Target.TemporaryToughness += ability.Toughness;
                break;
            case GoldfishLandAction.Scry:
                OrderLandCards(ability.Count);
                break;
            case GoldfishLandAction.CreateToken:
                MakeTokens(ability.Token!.Value, ability.Count);
                break;
            case GoldfishLandAction.GraveyardToTop:
                if (choice.Graveyard is not { } target || !LandTargetAvailable(choice) || !TakeFromGraveyard(target.CardId))
                {
                    return false;
                }
                PutOnTop(target.CardId);
                break;
        }
        return true;
    }
}
