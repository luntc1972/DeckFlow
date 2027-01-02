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

        int best = _remaining - 1;
        for (int i = best; i >= Math.Max(0, _remaining - count); i--)
        {
            int id = _library[i];
            RecordSlotAccess(id);
            if (Policy.Score(id, Card(id)) > Policy.Score(_library[best], Card(_library[best])))
            {
                best = i;
            }
        }
        SwapLibraryCards(best, _remaining - 1);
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

        // Choosing only the additional draws is legal even after a response changed the hand.
        using var deferred = _triggers!.DeferUntilRuleCompletes();
        int[] extra = Library[^effect.Amount..].ToArray();
        Draw(effect.Amount);
        foreach (int id in extra.Where(Hand.Contains).OrderByDescending(id => Policy.Score(id, Card(id))))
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
