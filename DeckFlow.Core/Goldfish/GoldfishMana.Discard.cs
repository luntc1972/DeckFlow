using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Plans and commits supported mana abilities with discard costs.</summary>
internal sealed partial class GoldfishMana
{
    private static readonly Cost BogWitchSeed = new() { Symbols = [new Symbol(ManaColor.Black)] };

    /// <summary>Before Niv draws, use spare permanents only when Skirge can bridge the entire gap.</summary>
    internal void PrepareRevenantDraw()
    {
        int needed = player.DescendShortfall;
        if (needed == 0 || player.Hand.Count < needed || player.Library.IsEmpty || !HasLiveSkirge()
            || !player.Board.Exists(p => !p.Land && p.Card.Effects.Any(e => e.RequiresDescendEight && p.IsActive(e))))
        {
            return;
        }

        Span<int> discards = stackalloc int[8];
        int count = 0;
        foreach (int id in player.Hand)
        {
            var card = player.Card(id);
            if ((card.IsPermanent || card.IsLand) && card.Name != "Ulamog, the Infinite Gyre"
                && CanDiscardForMana(id, -1, []))
            {
                discards[count++] = id;
                if (count == needed)
                {
                    break;
                }
            }
        }

        if (count == needed)
        {
            foreach (int id in discards[..count])
            {
                if (player.HasDescendEight || !HasLiveSkirge() || !player.ActivateDiscardMana(id, 1))
                {
                    break;
                }
            }
        }
    }

    /// <summary>Tests whether a legal Skirge or Bog Witch activation can fund the payment.</summary>
    internal bool CanPayAfterDiscardMana(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0) =>
        CanPayAfterSkirge(cost, tax, reserve, excluded, unavailable, pending, effectLife)
        || FindBogWitchPlan(cost, tax, reserve, excluded, unavailable, pending, effectLife) is not null;

    /// <summary>Commits one useful discard-mana activation with its modeled costs.</summary>
    internal bool TryActivateDiscardManaFor(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0)
    {
        if (!player.HasDiscardMana)
        {
            return false;
        }

        int discard = SelectManaDiscard(excluded, pending);
        if (discard < 0)
        {
            return false;
        }

        if (CanPayAfterSkirge(cost, tax, reserve, excluded, unavailable, pending, effectLife))
        {
            return player.ActivateDiscardMana(discard, 1);
        }

        if (FindBogWitchPlan(cost, tax, reserve, excluded, unavailable, pending, effectLife) is not { } witch)
        {
            return false;
        }

        Span<int> seedExcluded = stackalloc int[unavailable.Length + 1];
        unavailable.CopyTo(seedExcluded);
        seedExcluded[^1] = witch.Id;
        if (!Pay(BogWitchSeed, unavailable: seedExcluded))
        {
            return false;
        }

        player.Tap(witch);
        return player.ActivateDiscardMana(discard, 3);
    }

    /// <summary>Finds a ready Witch and forecasts payment after the exact black seed is spent.</summary>
    private Permanent? FindBogWitchPlan(Cost cost, int tax, Cost? reserve, int excluded,
        ReadOnlySpan<int> unavailable, ReadOnlySpan<int> pending, int effectLife)
    {
        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        if (!player.HasBogWitchMana || player.Driver.Finished || !cost.IsPayable || life < 0
            || SelectManaDiscard(excluded, pending) < 0
            || (_groups is not null && Pay(cost, tax, spend: false, reserve: reserve, unavailable: unavailable, effectLife: effectLife)))
        {
            return null;
        }

        Span<int> seedExcluded = stackalloc int[unavailable.Length + 1];
        unavailable.CopyTo(seedExcluded);
        foreach (Permanent witch in player.Board)
        {
            if (witch.Id < 0 || witch.Removed || witch.Tapped || !player.Ready(witch) || unavailable.Contains(witch.Id)
                || !witch.Card.Effects.Any(effect => effect.Kind == EffectKind.BogWitchDiscardMana && witch.IsActive(effect)))
            {
                continue;
            }

            seedExcluded[^1] = witch.Id;
            Refresh(seedExcluded, cost: cost, reserve: reserve);
            int option = 0;
            do
            {
                if (!CanPay(BogWitchSeed, tax: 0, reserve: null, life)
                    || !SurvivesPayment(BogWitchSeed, 0, null, life, _sourceCount, false, _floating.Count, out int seedDamage))
                {
                    continue;
                }

                int used = Array.IndexOf(_spent, 1, 0, _sourceCount);
                int floating = _floating.Count;
                if (used < 0 || !SpendForecastWitchSeed(used, ref floating))
                {
                    continue;
                }

                AddForecastFloating(new Mana(ManaColor.Black, 3), floating++);
                bool persistent = player.Driver.KeepsReserveUntapped;
                if (CanPay(cost, tax, reserve, life - seedDamage, persistentReserve: persistent, floatingCount: floating)
                    && SurvivesPayment(cost, tax, reserve, life - seedDamage, _sourceCount, persistent, floating, out _))
                {
                    return witch;
                }
            }
            while (TryNextForecast(seedExcluded, cost, reserve, option++, extraPips: 1));
        }

        return null;
    }

    /// <summary>Debits the forecast seed source so the target spell cannot reuse its spent mana.</summary>
    private bool SpendForecastWitchSeed(int used, ref int floating)
    {
        Mana remaining = _sources[used] with { Amount = _sources[used].Amount - 1 };
        if (used <= floating || _groups?.IsGroupSlot(used) == true)
        {
            _sources[used] = remaining;
            return true;
        }

        if (_owners[used] is not { Land: true } land || land.Card.SacrificeMana.Amount > 0)
        {
            return false;
        }

        // The exact land that supplied black is tapped, even when it could have supplied another color.
        for (int index = floating + 1; index < _sourceCount; index++)
        {
            if (_owners[index] == land)
            {
                _sources[index] = default;
            }
        }

        if (remaining.Amount > 0)
        {
            AddForecastFloating(remaining, floating++);
        }

        return true;
    }

    /// <summary>Inserts hypothetical floating mana before the persistent sources used for reserve checks.</summary>
    private void AddForecastFloating(Mana mana, int index)
    {
        Add(mana);
        InsertForecastFloatingMana(index, _sourceCount - 1, mana);
    }
}
