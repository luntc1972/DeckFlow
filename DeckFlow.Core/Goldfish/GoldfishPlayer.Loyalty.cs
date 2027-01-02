using static DeckFlow.Core.Goldfish.GoldfishCard;
using LoyaltyAction = DeckFlow.Core.Goldfish.GoldfishLoyaltyMode.Action;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _stormEmblems;
    private List<Effect>? _castEmblems;

    private int _temporarySpellDiscount;

    private bool OtherPermanentOfColor(Permanent source, ManaColor color) =>
        Board.Exists(p => p != source && !p.Removed && (p.Card.PermanentColors & color) != 0);

    internal bool LegalLoyaltyOpponent(GoldfishLoyaltyMode mode, int? position)
    {
        if (mode.Kind != LoyaltyAction.DamageThenDrawIfColor)
        {
            return position is null;
        }
        return position is int target && (Driver is not TableGame.Seat seat ||
            ((uint)target < (uint)seat.Game.Seats.Length && target != seat.Position && seat.Game.CanTargetPlayer(seat, seat.Game.Seats[target])));
    }

    internal bool CanPayLoyalty(Permanent source, GoldfishLoyaltyMode mode) =>
        _inOwnTurn && !Driver.Finished && !source.Removed && !source.Land && source.Card.IsPlaneswalker
        && Board.Contains(source) && source.Card.LoyaltyModes.Contains(mode) && source.LoyaltyCounters + mode.Cost >= 0
        && _lastLoyaltyTurn?.GetValueOrDefault(source, -1) != Driver.Turn;

    internal bool LegalLoyaltyTarget(Permanent source, GoldfishLoyaltyMode mode, Permanent? target)
    {
        if (mode.Target is null)
        {
            return target is null;
        }
        return target is not null && !target.Removed && Board.Contains(target) && mode.Target.Matches(target, source)
            && (target.Creature ? GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, target)
                : GoldfishCounterEngineCards.CanTargetForCounter(source, target));
    }

    private Permanent? ChooseLoyaltyTarget(Permanent source, GoldfishLoyaltyMode mode)
    {
        Permanent? tapped = null;
        foreach (var target in Board)
        {
            if (!LegalLoyaltyTarget(source, mode, target))
            {
                continue;
            }
            if (mode.CounterIf?.Matches(target, source) == true)
            {
                return target;
            }
            if (target.Tapped)
            {
                tapped ??= target;
            }
        }
        return tapped;
    }

    private bool HasLoyaltySearchResult(GoldfishLoyaltyMode mode)
    {
        foreach (int id in Library)
        {
            if (mode.AcceptsCard(Card(id)))
            {
                return true;
            }
        }
        return false;
    }

    private void TryActivateLoyalty(Permanent source)
    {
        var seat = Driver as TableGame.Seat;
        var pilot = seat?.Game.StackPilot;
        if (pilot is not null && !pilot.PrepareActivation(seat!))
        {
            return;
        }
        foreach (var mode in source.Card.LoyaltyModes)
        {
            // Printed costs determine legality. Remaining counters and hand size guide policy.
            if (!CanPayLoyalty(source, mode) || source.LoyaltyCounters + mode.Cost < mode.KeepLoyalty
                || (mode.Require == GoldfishLoyaltyMode.Requirement.OtherPermanentOfColor && !OtherPermanentOfColor(source, mode.Colors))
                || (mode.Require == GoldfishLoyaltyMode.Requirement.Creature && !Board.Exists(c => c.Creature && !c.Removed))
                || (mode.Require == GoldfishLoyaltyMode.Requirement.InstantOrSorceryInHand && !Hand.Any(id => Card(id).IsInstantOrSorcerySpell))
                || (mode.Require == GoldfishLoyaltyMode.Requirement.LibraryMatch && !HasLoyaltySearchResult(mode))
                || (mode.MaxHand is int maximum && Hand.Count > maximum))
            {
                continue;
            }
            var target = mode.Target is null ? null : ChooseLoyaltyTarget(source, mode);
            if (mode.Target is not null && target is null)
            {
                continue;
            }
            int? opponent = mode.Kind == LoyaltyAction.DamageThenDrawIfColor ? Driver.ChooseDamageTarget() : null;
            if (!LegalLoyaltyOpponent(mode, opponent))
            {
                continue;
            }
            if (pilot is not null)
            {
                pilot.ActivateLoyalty(seat!, source, mode, target, opponent);
            }
            else
            {
                PayLoyalty(source, mode);
                ResolveLoyalty(source, mode, target, opponent);
            }
            return;
        }
    }

    internal void PayLoyalty(Permanent source, GoldfishLoyaltyMode mode)
    {
        (_lastLoyaltyTurn ??= new())[source] = Driver.Turn;
        source.LoyaltyCounters += mode.Cost;
        RecordCounterPlacement(source, Math.Max(0, mode.Cost));
        if (source.AnimatedByCounterEquipment ? GoldfishEffects.Toughness(this, source) <= 0 : source.LoyaltyCounters == 0)
        {
            Remove(source);
        }
    }

    // The ability can resolve after paying its cost has removed its source.
    internal bool ResolveLoyalty(Permanent source, GoldfishLoyaltyMode mode, Permanent? target, int? opponent = null)
    {
        if (!LegalLoyaltyTarget(source, mode, target) || !LegalLoyaltyOpponent(mode, opponent))
        {
            return false;
        }
        switch (mode.Kind)
        {
            case LoyaltyAction.ReduceInstantSorceryCost:
                _temporarySpellDiscount += mode.Count;
                break;
            case LoyaltyAction.DamageThenDrawIfColor:
                Driver.DealDamageAndGainLife(opponent!.Value, mode.Count, 0);
                if (!Driver.Finished && OtherPermanentOfColor(source, mode.Colors))
                {
                    Draw(1);
                }
                break;
            case LoyaltyAction.SearchLibrary:
                SearchForMatchingCard(mode.AcceptsCard);
                break;
            case LoyaltyAction.Untap:
                var recipient = target!;
                recipient.Tapped = false;
                if (mode.CounterIf?.Matches(recipient, source) == true)
                {
                    GoldfishEffects.AddPowerCounters(this, recipient, mode.Count);
                }
                break;
            case LoyaltyAction.AddMana:
                Mana.Float(new Mana(mode.Colors, mode.Count));
                break;
            case LoyaltyAction.Draw:
                Draw(mode.Count);
                if (mode.TeamCounters && !Driver.Finished)
                {
                    int counters = Hand.Count;
                    foreach (var creature in Board.Where(p => p.Creature && !p.Removed).ToArray())
                    {
                        GoldfishEffects.AddPowerCounters(this, creature, counters);
                    }
                }
                break;
            case LoyaltyAction.Scry:
                if (TopCard >= 0 && Card(TopCard).IsLand && Hand.Any(i => Card(i).IsLand))
                {
                    int top = TopCard;
                    RemoveTop();
                    PutOnBottom(top);
                }
                break;
            case LoyaltyAction.CopyNextInstantOrSorcery:
                ScheduleNextSpellCopy();
                break;
            case LoyaltyAction.CreateToken:
                MakeTokens(mode.Token!.Value, mode.Count);
                break;
            case LoyaltyAction.CreateCreatureToken:
            case LoyaltyAction.CreateProwessToken:
                GoldfishEffects.CreateToken(this, mode.Power, subtypes: [mode.Subtype!], toughness: mode.Toughness,
                    colors: mode.Colors, prowess: mode.Kind == LoyaltyAction.CreateProwessToken);
                break;
            case LoyaltyAction.SurveilToHand:
                // Leave a miss on top. On a hit, perform both zone changes without drawing.
                int id = TopCard;
                if (id >= 0 && !Card(id).IsCreature && !Card(id).IsLand)
                {
                    RemoveTop();
                    RecordGraveyardCard(id);
                    if (TakeFromGraveyard(id))
                    {
                        PutIntoHand(id);
                    }
                }
                break;
            case LoyaltyAction.DrawDiscard:
                Draw(mode.Count);
                DiscardCards(mode.Discard);
                break;
            case LoyaltyAction.DrawAndGrantStorm:
                Draw(mode.Count);
                _stormEmblems++;
                break;
            case LoyaltyAction.GrantDamageOnCast:
            case LoyaltyAction.GrantDrawOnCast:
                EffectKind kind = mode.Kind == LoyaltyAction.GrantDrawOnCast ? EffectKind.Draw : EffectKind.DamageAnyTarget;
                (_castEmblems ??= []).Add(new Effect(kind, Trigger.SpellCast, mode.Count));
                break;
        }
        return true;
    }

    private void TriggerCastEmblems()
    {
        if (_castEmblems is null)
        {
            return;
        }
        foreach (var effect in _castEmblems)
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
            {
                pilot.CaptureCastEmblem(this, effect);
            }
            else if (effect.Kind == EffectKind.Draw)
            {
                Draw(effect.Amount);
            }
            else
            {
                Driver.DrainOpponents(true, effect.Amount, null);
            }
        }
    }
}
