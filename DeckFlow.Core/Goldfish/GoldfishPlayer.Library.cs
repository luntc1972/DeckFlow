using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    internal sealed partial class Permanent
    {
        internal int LastLibraryOrderTurn { get; set; } = -1;
    }

    internal void ReorderLibrary(Permanent source, int count)
    {
        source.LastLibraryOrderTurn = Driver.Turn;
        if (_remaining == 0)
        {
            return;
        }

        // The library top is the last slot. Preserve the original order on ties.
        int first = Math.Max(0, _remaining - count);
        for (int i = _remaining - 1; i >= first; i--)
        {
            int id = _library[i];
            RecordSlotAccess(id);
            int score = Policy.Score(id, Card(id));
            for (int j = i; j < _remaining - 1; j++)
            {
                int previous = _library[j + 1];
                if (Policy.Score(previous, Card(previous)) >= score)
                {
                    break;
                }
                SwapLibraryCards(j, j + 1);
            }
        }
    }

    internal void DrawThenTop(Permanent source)
    {
        Draw(1);
        if (!source.Removed && Board.Contains(source))
        {
            RemoveFromBoard(source);
            if (source.Id >= CommanderCount)
            {
                PutOnTop(source.Id);
            }
        }
    }

    internal void DrawThenPayOrTop(Effect effect)
    {
        // Budget the whole draw before deciding how many cards to keep. Rival
        // draw triggers wait until this ability finishes, even for returned cards.
        int keep = effect.Amount;
        while (keep > 0 && !CanPayForLifeDraw(effect.Amount, effect.LifeReserve + keep * effect.DrawLifeLoss))
        {
            keep--;
        }
        if (keep == 0)
        {
            return;
        }

        using var deferred = _triggers!.DeferUntilRuleCompletes();
        Draw(effect.Amount);
        // Choose among all this turn's draws still in hand. Leave the best unchosen
        // cards in hand for free, then pay for the best of the chosen cards first.
        var chosen = Hand.Where(id => _drawnIntoHand?.Contains(id) == true)
            .OrderBy(id => Policy.Score(id, Card(id))).Take(effect.Amount).Reverse();
        foreach (int id in chosen)
        {
            if (keep > 0 && Driver.Life > effect.LifeReserve + effect.DrawLifeLoss)
            {
                keep--;
                Driver.ChangeLife(-effect.DrawLifeLoss, checkForLoss: true);
            }
            else if (Hand.Remove(id))
            {
                PutOnTop(id);
            }
        }
    }

    // Both payments cast a noncreature spell. A forecast may use restricted mana,
    // but only a real card slot can receive credit for spending it.
    private Cost SearchManaCost(int x, int? id = null) => new()
    {
        Generic = x,
        InstantOrSorcerySpell = HasRestrictedMana,
        NoncreatureSpellSlot = !_models.HasCounterTransform ? 0 : id is int slot ? slot + 1 : -1,
    };

    // The printed symbols were already paid. Choose X now, but spend it only after
    // the scheduler accepts the spell and before publishing any cast triggers.
    internal GoldfishCard AnnounceSearch(GoldfishCard spell, bool free, Cost? reserve = null, ReadOnlySpan<int> unavailable = default)
    {
        if (spell.VariableSearch is not { } rule || spell.ChosenSearchX.HasValue)
        {
            return spell;
        }
        int x = free ? 0 : Math.Min(Mana.Available, rule.MaxX);
        while (x > 0 && !Mana.Pay(SearchManaCost(x), spend: false, reserve: reserve, unavailable: unavailable))
        {
            x--;
        }
        return spell with { ChosenSearchX = x, ManaValue = spell.ManaValue + x };
    }

    /// <summary>Prioritizes modeled combo pieces and breaks ties by mana value.</summary>
    private int ChooseHighestValueCard(IReadOnlyList<int> cards, Func<GoldfishCard, bool> eligible)
    {
        int best = -1;
        double score = -1;
        foreach (int id in cards)
        {
            var card = Card(id);
            double value = card.ManaValue + (Policy.IsPiece(id) ? 100 : 0);
            if (value > score && eligible(card))
            {
                best = id;
                score = value;
            }
        }

        return best;
    }

    private void ResolveVariableSearch(CreatureSearch rule, int x)
    {
        using var deferred = _triggers!.DeferUntilRuleCompletes();
        bool Eligible(GoldfishCard card) => card.IsCreature && card.ManaValue <= x;
        int target = ChooseHighestValueCard(Library.ToArray(), Eligible);
        int buried = rule.Graveyard ? ChooseHighestValueCard(Graveyard, Eligible) : -1;
        if (buried >= 0 && (target < 0 || (Policy.IsPiece(buried) && !Policy.IsPiece(target))))
        {
            if (TakeFromGraveyard(buried))
            {
                ResolvePlacement(buried, queueEntryEffects: true);
            }
        }
        else
        {
            var search = CaptureLibrarySearch();
            if (target >= 0)
            {
                SetAside(Library.IndexOf(target));
            }
            Shuffle();
            if (target >= 0)
            {
                ResolvePlacement(target, queueEntryEffects: true);
            }
            search?.Resolve();
        }

        if (rule.TeamThreshold is int threshold && x >= threshold)
        {
            foreach (var creature in Board.Where(p => p.Creature))
            {
                creature.TemporaryPower += x;
                creature.TemporaryToughness += x;
                creature.TemporaryHaste = true;
            }
        }
    }
}
