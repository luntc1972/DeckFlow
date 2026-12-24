using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishMana(GoldfishPlayer player)
{
    internal const ManaColor AnyColor = ManaColor.White | ManaColor.Blue | ManaColor.Black | ManaColor.Red | ManaColor.Green;

    private readonly Mana[] _sources = new Mana[104];
    private readonly GoldfishPlayer.Permanent?[] _owners = new GoldfishPlayer.Permanent?[104];
    private readonly int[] _spent = new int[104];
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

    internal bool Pay(Cost cost, int tax = 0, bool spend = true, Cost? reserve = null, ReadOnlySpan<int> unavailable = default)
    {
        Refresh(unavailable);
        if (cost.Generic + cost.Symbols.Count + tax > Total()
            || !ManaPayment.TryPay(_sources.AsSpan(0, _sourceCount), cost,
                _spent.AsSpan(0, _sourceCount), (int)Math.Ceiling(player.Game.Life) - 1, tax)
            || (reserve is not null && !LeavesAnswer(reserve, cost.Life)))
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

    private bool LeavesAnswer(Cost cost, int lifeSpent)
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

        return ManaPayment.TryPay(remaining, cost, spent, (int)Math.Ceiling(player.Game.Life) - 1 - lifeSpent);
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
