using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        private int _looseLore;

        internal int LoreCounters
        {
            get => Saga?.Lore ?? _looseLore;
            set
            {
                if (Saga is { } saga)
                {
                    saga.Lore = value;
                }
                else
                {
                    _looseLore = value;
                }
            }
        }

        internal bool StoresCounters => Card.Effects.Any(e => e.Kind == EffectKind.StoreCounters && IsActive(e));
    }

    internal sealed record CounterSnapshot(int Power, int Foreshadow, int Loyalty, int Lore, int Charge, int Time)
    {
        internal static CounterSnapshot From(Permanent source) =>
            new(source.PowerCounters, source.ForeshadowCounters, source.LoyaltyCounters, source.LoreCounters, source.Charge, source.TimeCounters);
    }

    private int DrawsThisTurn => _lastModelDrawTurn == Driver.Turn ? _modelDraws : 0;

    internal static bool NeedsCounterRecipient(Effect effect) =>
        effect.Kind is EffectKind.DrawCounters or EffectKind.ExtraDrawCounters or EffectKind.MoveCounters;

    internal bool LegalCounterRecipient(Permanent source, Permanent recipient, Effect effect) =>
        !recipient.Removed && recipient.Creature && Board.Contains(recipient)
        && (source != recipient || effect.Kind != EffectKind.MoveCounters)
        && GoldfishCounterEngineCards.CanTargetControlledCreature(this, source, recipient);

    internal Permanent? CounterRecipient(Permanent source, Effect effect) =>
        Board.Where(p => LegalCounterRecipient(source, p, effect))
            .OrderByDescending(p => Ready(p) && !p.Tapped).ThenByDescending(p => p.Power).FirstOrDefault();

    internal void ResolveCounterGrant(Permanent source, Permanent recipient, Effect effect)
    {
        if (effect.Kind == EffectKind.MoveCounters)
        {
            if (source.Removed || !Board.Contains(source) || source.CounterCount == 0 || source.PowerCounters < 0)
            {
                return;
            }
            var counters = CounterSnapshot.From(source);
            new CounterPayment(source, counters.Power, counters.Foreshadow, counters.Loyalty, counters.Lore, counters.Charge, counters.Time).Spend(this);
            PlaceCounters(recipient, counters);
            return;
        }

        int amount = effect.Kind == EffectKind.ExtraDrawCounters ? DrawsThisTurn - effect.Amount : effect.Amount;
        if (amount > 0)
        {
            GoldfishEffects.AddPowerCounters(this, recipient, amount);
        }
    }

    private void StoreDepartingCounters(Permanent departing)
    {
        var counters = CounterSnapshot.From(departing);
        foreach (var source in Board.Where(p => p != departing && !p.Removed && p.StoresCounters).ToArray())
        {
            if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } pilot })
            {
                pilot.CaptureCounters(this, source, counters);
            }
            else
            {
                PlaceCounters(source, counters);
            }
        }
    }

    private void PlaceLore(Permanent target, int amount)
    {
        if (target.Saga is not null)
        {
            AddLore(target, amount);
        }
        else
        {
            target.LoreCounters += CounterAmount(target.Card, amount);
            RecordCounterPlacement(target, amount);
        }
    }

    internal void PlaceCounters(Permanent target, CounterSnapshot counters)
    {
        if (target.Removed || !Board.Contains(target))
        {
            return;
        }
        using var scope = _triggers!.DeferUntilRuleCompletes();
        if (counters.Power > 0)
        {
            GoldfishEffects.AddPowerCounters(this, target, counters.Power);
        }
        else if (counters.Power < 0)
        {
            int amount = CounterAmount(target.Card, -counters.Power);
            target.PowerCounters -= amount;
            target.Power -= amount;
        }
        if (counters.Time > 0)
        {
            target.TimeCounters += CounterAmount(target.Card, counters.Time);
            RecordCounterPlacement(target, counters.Time);
        }
        if (counters.Foreshadow > 0)
        {
            target.ForeshadowCounters += CounterAmount(target.Card, counters.Foreshadow);
            RecordCounterPlacement(target, counters.Foreshadow);
        }
        if (counters.Loyalty > 0)
        {
            target.LoyaltyCounters += CounterAmount(target.Card, counters.Loyalty);
            RecordCounterPlacement(target, counters.Loyalty);
        }
        if (counters.Lore > 0)
        {
            PlaceLore(target, counters.Lore);
        }
        AddCharge(target, counters.Charge);
    }
}
