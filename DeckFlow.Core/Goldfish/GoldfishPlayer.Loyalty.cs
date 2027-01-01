using static DeckFlow.Core.Goldfish.GoldfishCard;
using LoyaltyAction = DeckFlow.Core.Goldfish.GoldfishLoyaltyMode.Action;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private int _stormEmblems;
    private List<Effect>? _castEmblems;

    internal bool CanPayLoyalty(Permanent source, GoldfishLoyaltyMode mode) =>
        _inOwnTurn && !Driver.Finished && !source.Removed && !source.Land && source.Card.IsPlaneswalker
        && Board.Contains(source) && source.Card.LoyaltyModes.Contains(mode) && source.LoyaltyCounters + mode.Cost >= 0
        && _ralUsed?.GetValueOrDefault(source, -1) != Driver.Turn;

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
                || (mode.MaxHand is int maximum && Hand.Count > maximum))
            {
                continue;
            }
            if (pilot is not null)
            {
                pilot.ActivateLoyalty(seat!, source, mode);
            }
            else
            {
                PayLoyalty(source, mode);
                ResolveLoyalty(mode);
            }
            return;
        }
    }

    internal void PayLoyalty(Permanent source, GoldfishLoyaltyMode mode)
    {
        (_ralUsed ??= new())[source] = Driver.Turn;
        source.LoyaltyCounters += mode.Cost;
        if (source.AnimatedByCounterEquipment ? GoldfishEffects.Toughness(this, source) <= 0 : source.LoyaltyCounters == 0)
        {
            Remove(source);
        }
    }

    // The ability can resolve after paying its cost has removed its source.
    internal void ResolveLoyalty(GoldfishLoyaltyMode mode)
    {
        switch (mode.Kind)
        {
            case LoyaltyAction.AddMana:
                Mana.Float(new Mana(mode.Colors, mode.Count));
                break;
            case LoyaltyAction.CreateProwessToken:
                GoldfishEffects.CreateToken(this, mode.Power, subtypes: [mode.Subtype!], toughness: mode.Toughness,
                    colors: mode.Colors, prowess: true);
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
                        Hand.Add(id);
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
