namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    // An ability on the stack retains its original target even if another card becomes a better choice.
    internal sealed record LandActivationChoice(Permanent Source, GoldfishLandActivation Ability, Permanent? Helper,
        GraveyardTarget? Graveyard, Permanent? Target = null)
    {
        internal int X { get; init; }
        internal bool PreserveSource { get; init; }
        internal bool PreserveTreasures { get; init; }
    }

    // Only the specific postcombat preferences run here. Other utility lands already had their main-phase decision.
    private void ActivatePostcombatLands()
    {
        if (!_models.HasPostcombatLandActivations || Driver.Finished || Policy.PassOnOptionalActions)
        {
            return;
        }
        foreach (var land in Board.Where(piece => piece.Land && piece.Card.LandActivation?.Policy?.AfterCombat == true).ToArray())
        {
            if (Driver.Finished || Policy.PassOnOptionalActions)
            {
                break;
            }
            if (!land.Removed && !land.Tapped && land.Card.LandActivation is { Policy.AfterCombat: true } ability)
            {
                OfferLandActivation(land, ability);
            }
        }
    }

    private void OfferLandActivation(Permanent land, GoldfishLandActivation ability)
    {
        if (!AfterCombat && ability.Policy?.AfterCombat == true)
        {
            return;
        }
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

        if (ability.Policy is { } policy && Board.Count(piece => piece.Land && !piece.Removed) < policy.MinimumLands)
        {
            return;
        }
        if (ability.Action == GoldfishLandAction.SearchToHand && !HasLandSearchCandidate(ability))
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

        var choice = new LandActivationChoice(land, ability, null, target)
        {
            PreserveSource = true,
            PreserveTreasures = ability.XSymbols > 0 && ability.Token == GoldfishTokenType.Treasure,
        };
        if (ability.XSymbols > 0)
        {
            int low = 0;
            int high = Mana.Available / ability.XSymbols;
            while (low < high)
            {
                int probe = low + (high - low) / 2 + 1;
                if (PayLandActivation(choice with { X = probe }, spend: false))
                {
                    low = probe;
                }
                else
                {
                    high = probe - 1;
                }
            }
            if (low < (ability.Policy?.MinimumX ?? 1))
            {
                return;
            }
            choice = choice with { X = low };
        }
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

    // Looking for a profitable search is a pilot preference. The card itself is selected only on resolution.
    private bool HasLandSearchCandidate(GoldfishLandActivation ability)
    {
        foreach (int id in Library)
        {
            if ((Card(id).Types & ability.SearchType) != 0)
            {
                return true;
            }
        }
        return false;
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

    private bool CanTargetFromLand(Permanent source, GoldfishLandActivation ability, Permanent piece)
    {
        bool eligible = ability.Target switch
        {
            GoldfishLandTarget.Creature => piece.Creature,
            GoldfishLandTarget.LegendaryCreature => piece.Creature && piece.Card.IsLegendary,
            GoldfishLandTarget.LegendaryPermanent => piece.Card.IsLegendary,
            _ => false,
        };
        return eligible && !piece.Removed && (piece.Creature
            ? GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, piece)
            : GoldfishCounterEngineCards.CanTargetForCounter(source, piece));
    }

    private bool HasValidLandTarget(LandActivationChoice choice) =>
        choice.Target is { } target && Board.Contains(target) && CanTargetFromLand(choice.Source, choice.Ability, target);

    /// <summary>Checks all activation conditions and excludes both tap costs when finding a mana payment.</summary>
    internal bool PayLandActivation(LandActivationChoice choice, bool spend)
    {
        var (source, ability, helper, _, target) = choice;
        if (Driver.Finished || source.Removed || !Board.Contains(source)
            || (ability.TapSource && (source.Tapped || !Ready(source)))
            || (source.Land ? source.LandActivation != ability
                : !source.Card.Effects.Any(effect => effect.TargetedTap == ability && source.IsActive(effect)))
            || (ability.MinimumArtifacts > 0 && ArtifactCount < ability.MinimumArtifacts)
            || choice.X < 0 || (ability.XSymbols == 0 ? choice.X != 0 : choice.X > int.MaxValue / ability.XSymbols)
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
        var cost = ability.XSymbols == 0 ? ability.Cost
            : ability.Cost with { HasX = false, Generic = ability.XSymbols * choice.X };
        if (!Mana.Pay(cost, spend: spend, reserve: Policy.TableReserve(), reserved: reserved,
            preserveTreasures: choice.PreserveTreasures))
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
            if (ability.Sacrifice)
            {
                Remove(source);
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
            case GoldfishLandAction.CreateToken when ability.ScalingToken is { } kind:
                MakeScalingToken(kind);
                break;
            case GoldfishLandAction.CreateToken:
                MakeTokens(ability.Token!.Value, ability.XSymbols > 0 ? choice.X : ability.Count);
                break;
            case GoldfishLandAction.SearchToHand:
                SearchFromLand(card => (card.Types & ability.SearchType) != 0, battlefield: false);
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
