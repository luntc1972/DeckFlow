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
        TableRemoval.Target castTarget = default)
    {
        int effectLife = DiscardAndCastLoss(excluded, default, castTarget);
        return CanPayAfterSkirge(cost, tax, reserve, excluded, default, default, effectLife)
            || FindBogWitchPlan(cost, tax, reserve, excluded, default, default, effectLife) is not null;
    }

    /// <summary>Commits one useful discard-mana activation with its modeled costs.</summary>
    internal bool TryActivateDiscardManaFor(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, TableRemoval.Target castTarget = default)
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

        int effectLife = DiscardAndCastLoss(excluded, pending, castTarget);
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
        if (!Pay(BogWitchSeed, unavailable: seedExcluded, effectLife: effectLife))
        {
            return false;
        }

        player.Tap(witch);
        return player.ActivateDiscardMana(discard, 3);
    }

    /// <summary>Budgets the discard reactions and the cast that the mana will fund.</summary>
    private int DiscardAndCastLoss(int excluded, ReadOnlySpan<int> pending, TableRemoval.Target castTarget)
    {
        var discard = GoldfishCastForecast.DiscardLoss(player);
        int castLoss = excluded >= 0 ? GoldfishCastForecast.LifeLoss(player, excluded, castTarget, earlierDraws: discard.Draws)
            : GoldfishCombos.ForecastPieceLoss(player, pending, earlierDraws: discard.Draws);
        return discard.Loss + castLoss;
    }

    /// <summary>Finds a ready Witch and forecasts payment after the exact black seed is spent.</summary>
    private Permanent? FindBogWitchPlan(Cost cost, int tax, Cost? reserve, int excluded,
        ReadOnlySpan<int> unavailable, ReadOnlySpan<int> pending, int effectLife)
    {
        int life = (int)Math.Ceiling(player.Driver.Life) - 1 - effectLife;
        if (!player.HasBogWitchMana || player.Driver.Finished || !cost.IsPayable || life < 0
            || SelectManaDiscard(excluded, pending) < 0)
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
            Refresh(seedExcluded);
            if (!CanPayForecastCost(BogWitchSeed, tax: 0, reserve: null, life, table: false, _floating.Count, out int seedPain))
            {
                continue;
            }

            int used = Array.IndexOf(_spent, 1, 0, _sourceCount);
            if (used < 0)
            {
                continue;
            }

            int floating = _floating.Count;
            if (SpendForecastWitchSeed(used, ref floating))
            {
                AddForecastFloating(new Mana(ManaColor.Black, 3), floating++);
                if (CanPayForecastCost(cost, tax, reserve, life - seedPain, player.Driver.KeepsReserveUntapped, floating, out _))
                {
                    return witch;
                }
            }
        }

        return null;
    }

    /// <summary>Debits the forecast seed source so the target spell cannot reuse its spent mana.</summary>
    private bool SpendForecastWitchSeed(int used, ref int floating)
    {
        Mana remaining = _sources[used] with { Amount = _sources[used].Amount - 1 };
        if (used <= floating)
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
        int moved = _sourceCount - index - 1;
        Array.Copy(_sources, index, _sources, index + 1, moved);
        Array.Copy(_owners, index, _owners, index + 1, moved);
        Array.Copy(_talismanSources, index, _talismanSources, index + 1, moved);
        _sources[index] = mana;
        _owners[index] = null;
        _talismanSources[index] = false;
    }
}
