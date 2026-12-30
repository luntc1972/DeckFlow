using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishMana
{
    private static readonly Cost BogWitchSeed = new() { Symbols = [new Symbol(ManaColor.Black)] };

    internal bool CanPayAfterDiscardMana(Cost cost, int tax = 0, Cost? reserve = null, int excluded = -1,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int effectLife = 0) =>
        CanPayAfterSkirge(cost, tax, reserve, excluded, unavailable, pending, effectLife)
        || FindBogWitchPlan(cost, tax, reserve, excluded, unavailable, pending, effectLife) is not null;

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
            if (!CanPay(BogWitchSeed, tax: 0, reserve: null, life))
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
                if (CanPay(cost, tax, reserve, life, persistentReserve: player.Driver.KeepsReserveUntapped, floatingCount: floating))
                {
                    return witch;
                }
            }
        }

        return null;
    }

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

    private void AddForecastFloating(Mana mana, int index)
    {
        Add(mana);
        Array.Copy(_sources, index, _sources, index + 1, _sourceCount - index - 1);
        _sources[index] = mana;
    }
}
