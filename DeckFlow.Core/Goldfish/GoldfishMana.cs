using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishMana(GoldfishPlayer player)
{
    internal const ManaColor AnyColor = ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green;

    private Mana[] _sources = new Mana[104];
    private GoldfishPlayer.Permanent?[] _owners = new GoldfishPlayer.Permanent?[104];
    private int[] _spent = new int[104];
    private readonly List<Mana> _floating = [];
    private int _sourceCount;

    internal int Treasure { get; set; }

    internal void Float(Mana mana)
    {
        if (mana.Amount > 0)
        {
            _floating.Add(mana);
        }
    }

    internal void ClearFloating() => _floating.Clear();

    internal int Available
    {
        get
        {
            Refresh();
            return Total();
        }
    }

    internal bool Enables(Cost cost, Mana source)
    {
        Refresh();
        int life = (int)Math.Ceiling(player.Game.Life) - 1;
        if (cost.Generic + cost.Symbols.Count > Total() + source.Amount
            || ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost, _spent, life))
        {
            return false;
        }

        Add(source);
        return ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost, _spent, life);
    }

    internal bool Pay(Cost cost, int tax = 0, bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default, int effectLife = 0)
    {
        Refresh(unavailable);
        if ((effectLife > 0 && player.Game.Life <= effectLife)
            || !CanPay(cost, tax, reserve, (int)Math.Ceiling(player.Game.Life) - 1 - effectLife))
        {
            return false;
        }

        if (!spend)
        {
            return true;
        }

        int floatingCount = _floating.Count;
        for (int i = 0; i < _sourceCount; i++)
        {
            int used = _spent[i];
            if (used == 0)
            {
                continue;
            }

            Mana remaining = _sources[i] with { Amount = _sources[i].Amount - used };
            if (i < floatingCount)
            {
                _floating[i] = remaining;
            }
            else if (i == floatingCount)
            {
                Treasure -= used;
            }
            else if (_owners[i] is { } owner)
            {
                if (owner.Card.SacrificeMana.Amount > 0 && owner.Card.PermanentMana.Amount == 0 && !owner.Land)
                {
                    player.Remove(owner);
                }
                else
                {
                    owner.Tapped = true;
                }

                Float(remaining);
            }
        }

        player.Game.Life -= cost.Life;
        return true;
    }

    internal List<int>? PlanRituals(Cost cost, int tax = 0, Cost? reserve = null,
        ReadOnlySpan<int> unavailable = default, ReadOnlySpan<int> pending = default, int excluded = -1, int effectLife = 0)
    {
        if (!cost.IsPayable || !player.Hand.Any(id => player.Card(id).RitualMana.Amount > 0))
        {
            return null;
        }

        Refresh(unavailable);
        int life = (int)Math.Ceiling(player.Game.Life) - 1;
        if (life < effectLife || CanPay(cost, tax, reserve, life - effectLife))
        {
            return null;
        }

        // Spend only scratch mana until a hand-order sequence pays for the follow-up.
        List<int> plan = [];
        int floatingCount = _floating.Count;
        foreach (int id in player.Hand)
        {
            GoldfishCard card = player.Card(id);
            if (card.RitualMana.Amount <= 0 || id == excluded || pending.Contains(id)
                || life < GoldfishPolicy.LifeLoss(card)
                || !CanPay(card.CastingCost, 0, null, life - GoldfishPolicy.LifeLoss(card)))
            {
                continue;
            }

            plan.Add(id);
            for (int i = 0; i < _sourceCount; i++)
            {
                _sources[i] = _sources[i] with { Amount = _sources[i].Amount - _spent[i] };
            }

            // Match real payment order: floating mana, Treasure, then untapped permanents.
            for (int i = floatingCount + 1; i < _sourceCount; i++)
            {
                if (_spent[i] == 0)
                {
                    continue;
                }

                Mana remaining = _sources[i];
                Array.Copy(_sources, floatingCount, _sources, floatingCount + 1, i - floatingCount);
                _sources[floatingCount++] = remaining;
            }

            Add(default);
            Array.Copy(_sources, floatingCount, _sources, floatingCount + 1, _sourceCount - floatingCount - 1);
            _sources[floatingCount++] = card.RitualMana;
            life -= card.CastingCost.Life + GoldfishPolicy.LifeLoss(card);
            if (life >= effectLife && CanPay(cost, tax, reserve, life - effectLife))
            {
                return plan;
            }
        }

        return null;
    }

    internal bool CastRituals(List<int> rituals, ReadOnlySpan<int> unavailable = default)
    {
        foreach (int id in rituals)
        {
            if (player.Game.Finished || !Pay(player.Card(id).CastingCost, unavailable: unavailable, effectLife: GoldfishPolicy.LifeLoss(player.Card(id)))
                || !player.Cast(id))
            {
                return false;
            }
        }

        return true;
    }

    private bool CanPay(Cost cost, int tax, Cost? reserve, int life) =>
        cost.Generic + cost.Symbols.Count + tax <= Total()
        && ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost,
            _spent.AsSpan(0, _sourceCount), life, tax)
        && (reserve is null || LeavesAnswer(reserve, life - cost.Life));

    private bool LeavesAnswer(Cost cost, int life)
    {
        if (cost.Generic + cost.Symbols.Count > Total() - SpentTotal())
        {
            return false;
        }

        Span<Mana> remaining = stackalloc Mana[_sourceCount];
        Span<int> spent = stackalloc int[_sourceCount];
        for (int i = 0; i < _sourceCount; i++)
        {
            remaining[i] = _sources[i] with { Amount = _sources[i].Amount - _spent[i] };
        }

        return ManaPayment.TryPay(remaining, cost, spent, life);
    }

    private void Refresh(ReadOnlySpan<int> unavailable = default)
    {
        _sourceCount = 0;
        foreach (Mana mana in _floating)
        {
            Add(mana);
        }

        Add(new Mana(AnyColor, Treasure));
        foreach (var permanent in player.Board)
        {
            if (permanent.Tapped || !player.Ready(permanent) || unavailable.Contains(permanent.Id))
            {
                continue;
            }

            GoldfishCard card = permanent.Card;
            Mana mana = permanent.Land ? card.LandMana
                : card.PermanentMana.Amount > 0 ? card.PermanentMana : card.SacrificeMana;
            if (mana.Amount > 0)
            {
                Add(mana, permanent);
            }
        }
    }

    private void Add(Mana mana, GoldfishPlayer.Permanent? owner = null)
    {
        if (_sourceCount == _sources.Length)
        {
            Array.Resize(ref _sources, _sourceCount * 2);
            Array.Resize(ref _owners, _sources.Length);
            Array.Resize(ref _spent, _sources.Length);
        }

        _sources[_sourceCount] = mana;
        _owners[_sourceCount++] = owner;
    }

    private int Total()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _sources[i].Amount;
        }

        return total;
    }

    private int SpentTotal()
    {
        int total = 0;
        for (int i = 0; i < _sourceCount; i++)
        {
            total += _spent[i];
        }

        return total;
    }
}
