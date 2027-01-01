using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishMana
{
    private readonly record struct DiscardOutlet(Permanent Source, Effect Ability)
    {
        internal Mana Output => new(Ability.DiscardManaColor, Ability.Amount);
    }

    /// <summary>Discard only if the spare permanent cards can enable a live descend ability.</summary>
    internal void PrepareDescendDraw(Cost? reserve = null)
    {
        if (!player.HasDiscardMana || player.Library.IsEmpty)
        {
            return;
        }
        int needed = player.NextDescendShortfall();
        if (needed == 0 || player.Hand.Count < needed)
        {
            return;
        }

        Span<int> discards = needed <= 10 ? stackalloc int[needed] : new int[needed];
        int count = 0;
        foreach (int id in player.Hand)
        {
            var card = player.Card(id);
            if (card.CanRemainForDescend
                && CanDiscardForMana(id, -1, []))
            {
                discards[count++] = id;
                if (count == needed)
                {
                    break;
                }
            }
        }
        if (count != needed)
        {
            return;
        }

        var plan = new DiscardOutlet[needed];
        if (!PlanPermanentDiscards(plan, reserve))
        {
            return;
        }
        for (int i = 0; i < needed; i++)
        {
            if (!player.ActivateDiscardMana(plan[i].Source, plan[i].Ability, discards[i], reserve: reserve))
            {
                break;
            }
        }
    }

    private bool PlanPermanentDiscards(Span<DiscardOutlet> plan, Cost? reserve)
    {
        int count = 0;
        int life = (int)Math.Ceiling(player.Driver.Life) - 1;
        RitualSources? forecast = null;
        foreach (var outlet in DiscardOutlets())
        {
            if (!player.CanActivateDiscardMana(outlet.Source, outlet.Ability, []))
            {
                continue;
            }
            if (!outlet.Ability.ActivationTaps)
            {
                plan.Fill(outlet);
                return true;
            }
            forecast ??= new RitualSources(_floating, Treasure);
            if (ForecastDiscard(outlet, forecast, [], ref life, reserve))
            {
                plan[count++] = outlet;
                if (count == plan.Length)
                {
                    return reserve is null || CanPayRitualPlanCost(new Cost(), 0, reserve, life,
                        player.Driver.KeepsReserveUntapped, forecast.Floating.Count, [], forecast, out _);
                }
            }
        }
        return false;
    }

    /// <summary>Looks for a discard sequence that funds the payment without changing the hand or battlefield.</summary>
    internal bool CanPayAfterDiscardMana(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0, int reserveCards = 0) =>
        FindDiscardPlan(cost, tax, reserve, excluded, unavailable, pending, effectLife, reserveCards) is not null;

    /// <summary>Commits one activation. The next decision sees any changes from discard triggers.</summary>
    internal bool TryActivateDiscardManaFor(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0, int reserveCards = 0)
    {
        if (FindDiscardPlan(cost, tax, reserve, excluded, unavailable, pending, effectLife, reserveCards) is not { } plan)
        {
            return false;
        }
        int discard = SelectManaDiscard(excluded, pending);
        return discard >= 0 && player.ActivateDiscardMana(plan.Source, plan.Ability, discard, unavailable, player.Driver.KeepsReserveUntapped ? reserve : null);
    }

    private DiscardOutlet? FindDiscardPlan(Cost cost, int tax, Cost? reserve, int excluded, ReadOnlySpan<int> unavailable,
        ReadOnlySpan<int> pending, int effectLife, int reserveCards)
    {
        if (!player.HasDiscardMana || player.Driver.Finished || !cost.IsPayable || player.Hand.Count == 0
            || !player.MayCastSequence(pending, excluded)
            || Pay(cost, tax, spend: false, reserve: reserve, unavailable: unavailable, effectLife: effectLife))
        {
            return null;
        }

        int usable = 0;
        foreach (int id in player.Hand)
        {
            if (CanDiscardForMana(id, excluded, pending))
            {
                usable++;
            }
        }
        // Keep enough cards in hand for an additional discard cost after paying for mana.
        if (reserveCards > 0)
        {
            usable = Math.Min(usable, player.Hand.Count - (player.Hand.Contains(excluded) ? 1 : 0) - reserveCards);
        }
        if (usable <= 0)
        {
            return null;
        }

        // Breadth first, so a paid tap can save multiple discards. Limit branching on copied
        // abilities and large hands. The single repeatable case below needs no search.
        var outlets = new List<DiscardOutlet>();
        foreach (var outlet in DiscardOutlets())
        {
            if (player.CanActivateDiscardMana(outlet.Source, outlet.Ability, unavailable))
            {
                outlets.Add(outlet);
            }
        }
        if (outlets.Count == 0)
        {
            return null;
        }

        int availableLife = (int)Math.Ceiling(player.Driver.Life) - 1;
        if (outlets.Count > 1 || outlets[0].Ability.ActivationTaps)
        {
            const int MaxForecasts = 128;
            int remaining = MaxForecasts;
            var states = new Queue<(RitualSources Sources, int Life, int Used, DiscardOutlet First)>();
            states.Enqueue((new RitualSources(_floating, Treasure), availableLife, 0, default));
            while (remaining > 0 && states.TryDequeue(out var state))
            {
                HashSet<Mana>? repeatable = null;
                foreach (var outlet in outlets)
                {
                    // Copies with the same free output lead to the same state. Recheck after each
                    // payment in case a prior activation sacrificed one of the sources.
                    if (state.Sources.Sacrificed?.Contains(outlet.Source) == true
                        || (outlet.Ability.ActivationTaps ? state.Sources.Spent.Contains(outlet.Source)
                            : !(repeatable ??= []).Add(outlet.Output)))
                    {
                        continue;
                    }
                    if (remaining-- <= 0)
                    {
                        break;
                    }
                    int life = state.Life;
                    var forecast = state.Sources.Fork();
                    if (!ForecastDiscard(outlet, forecast, unavailable, ref life, player.Driver.KeepsReserveUntapped ? reserve : null))
                    {
                        continue;
                    }
                    var first = state.Used == 0 ? outlet : state.First;
                    if (Covers(forecast, life, unavailable))
                    {
                        return first;
                    }
                    if (state.Used + 1 < usable && outlets.Count > 1)
                    {
                        states.Enqueue((forecast, life, state.Used + 1, first));
                    }
                }
            }
        }

        // A longer run can be funded by one repeatable outlet. Reassess after each discard.
        foreach (var outlet in outlets)
        {
            if (outlet.Ability.ActivationTaps)
            {
                continue;
            }
            var forecast = new RitualSources(_floating, Treasure);
            forecast.Floating.Add(outlet.Output with { Amount = outlet.Output.Amount * usable });
            if (Covers(forecast, availableLife, unavailable))
            {
                return outlet;
            }
        }
        return null;

        bool Covers(RitualSources forecast, int life, ReadOnlySpan<int> excludedSources) =>
            life >= effectLife && CanPayRitualPlanCost(cost, tax, reserve, life - effectLife,
                player.Driver.KeepsReserveUntapped, forecast.Floating.Count, excludedSources, forecast, out _);
    }

    // Break ties in favor of a repeatable ability to preserve other activations.
    private IEnumerable<DiscardOutlet> DiscardOutlets()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var source in player.Board)
            {
                foreach (var ability in source.Card.Effects)
                {
                    if (ability.Kind == EffectKind.DiscardMana && ability.ActivationTaps == (pass == 1))
                    {
                        yield return new(source, ability);
                    }
                }
            }
        }
    }

    private bool ForecastDiscard(DiscardOutlet outlet, RitualSources forecast, ReadOnlySpan<int> unavailable, ref int life, Cost? reserve = null)
    {
        if (forecast.Sacrificed?.Contains(outlet.Source) == true)
        {
            return false;
        }
        if (!outlet.Ability.ActivationTaps)
        {
            forecast.Floating.Add(outlet.Output);
            return true;
        }
        if (forecast.Spent.Contains(outlet.Source))
        {
            return false;
        }
        if (outlet.Ability.DiscardManaSeed is { } seed)
        {
            // Use the same payment ordering as a real activation. A seed can consume a dual, Treasure,
            // charge, or grouped Food pair, so the second payment needs an exact resource snapshot.
            var reserved = new ReservedPermanents(outlet.Source);
            if ((!HasAvailableGrantedActivation || !TrySeed(reserved with { PreferGrantedActivation = true }, life, unavailable, out int pain))
                && !TrySeed(reserved, life, unavailable, out pain))
            {
                return false;
            }
            life -= pain;
            SpendGroupedForecast(forecast, outlet.Output);

            bool TrySeed(ReservedPermanents hold, int lives, ReadOnlySpan<int> excluded, out int damage) =>
                TryPreparePayment(seed, 0, reserve, lives, player.Driver.KeepsReserveUntapped, excluded,
                    false, false, false, forecast, out _, out damage, null, hold);
        }
        else
        {
            forecast.Floating.Add(outlet.Output);
        }
        forecast.Spent.Add(outlet.Source);
        return true;
    }
}
