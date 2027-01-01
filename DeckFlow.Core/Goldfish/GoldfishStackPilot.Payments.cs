using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    private sealed record PaymentPlan(Cost Cost, int[] Unavailable);

    private PaymentPlan?[]? _paymentPlans;
    private Dictionary<GoldfishPlayer.Permanent, int>? _departedPower;

    internal delegate bool? PaymentChoice(int payer, int controller, int price);

    /// <summary>A scripted payer may opt in, decline, or return null for normal reserve policy.</summary>
    internal PaymentChoice? ChooseTaxPayment { get; init; }

    /// <summary>Keep current strategy on the payer. Trigger instances must not retain temporary combo buffers.</summary>
    internal void SetPaymentPlan(int payer, Cost cost, ReadOnlySpan<int> unavailable = default)
    {
        _paymentPlans ??= new PaymentPlan?[TableSimulator.SeatCount];
        _paymentPlans[payer] = new PaymentPlan(cost with { Symbols = cost.Symbols.ToArray() }, unavailable.ToArray());
    }

    internal void ClearPaymentPlan(int payer)
    {
        if (_paymentPlans is not null)
        {
            _paymentPlans[payer] = null;
        }
    }

    private void ResetPaymentPlans()
    {
        _departedPower?.Clear();
        if (_paymentPlans is not null)
        {
            Array.Clear(_paymentPlans);
        }
    }

    // Leaving and returning creates a new object even when the card ID stays the same.
    internal void BeforePaymentSourceLeaves(GoldfishPlayer owner, GoldfishPlayer.Permanent source)
    {
        if (source.Card.Rules.Any(rule => rule.When == GoldfishRuleEvent.OpponentCastsSpell
            && rule.Actions is [{ Action: GoldfishOperation.DrawUnlessPaid, SourcePower: true }]))
        {
            (_departedPower ??= new())[source] = GoldfishEffects.Power(owner, source);
        }
    }

    private int PaymentPower(GoldfishPlayer owner, GoldfishPlayer.Permanent source) =>
        _departedPower?.TryGetValue(source, out int power) == true ? power : GoldfishEffects.Power(owner, source);

    private void ResolvePayment(GoldfishPlayer owner, GoldfishPlayer.Permanent source, GoldfishRuleAction action, GoldfishPlayer caster)
    {
        var payer = (TableGame.Seat)caster.Driver;
        int controller = ((TableGame.Seat)owner.Driver).Position;
        int price = action.SourcePower ? Math.Max(0, PaymentPower(owner, source)) : action.Count;
        bool paid = false;
        if (payer.Loss is null)
        {
            bool? choice = ChooseTaxPayment?.Invoke(payer.Position, controller, price);
            var plan = _paymentPlans?[payer.Position];
            paid = choice != false && (price == 0 || caster.Mana.PayDrawTax(price, plan?.Cost, plan?.Unavailable, ignoreReserve: choice == true));
        }
        if (RecordTrace)
        {
            _trace.Add($"Tax payer={payer.Position} controller={controller} price={price} paid={paid}");
        }
        if (!paid && action.Choice != "decline")
        {
            owner.Draw(1);
        }
    }
}
