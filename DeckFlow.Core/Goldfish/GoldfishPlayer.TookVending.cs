namespace DeckFlow.Core.Goldfish;

/// <summary>Implements investigation, token creation batches, and supported Food sacrifice payments.</summary>
internal sealed partial class GoldfishPlayer
{
    /// <summary>Captures the resource and board state used to validate an investigation result.</summary>
    private sealed record InvestigationSnapshot(int ExtraFood, int Manufactors, int Bilbos, IReadOnlyList<Permanent> Listeners,
        IReadOnlyList<Permanent> CounterTargets);

    private InvestigationSnapshot? _investigationSnapshot;
    private readonly bool _hasTookFoodReplacement;
    private bool _applyTookVendingFoodReplacement;
    private int _reservedDraws;

    // This bounded line already reserves draws for Took's mandatory activations.
    /// <summary>Checks whether optional draws can be made without exhausting the remaining library.</summary>
    internal bool CanDrawOptionally(int count) => !_applyTookVendingFoodReplacement
        && Library.Length >= count + _reservedDraws;

    internal int TookFoodReplacementCount => _investigationSnapshot?.ExtraFood ?? CountTookFoodReplacements();

    /// <summary>Counts active Peregrin Took effects that add Food to a token creation event.</summary>
    private int CountTookFoodReplacements() => _hasTookFoodReplacement ? Board.Count(source => !source.Removed
        && source.Card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.ReplaceTokenWithAdditionalFood
            && source.IsActive(effect))) : 0;

    /// <summary>Completes entry for one creature token and applies the supported Food replacements.</summary>
    internal void CreatureTokenEntered(Permanent creature, int extraFood)
    {
        QueueCreatureEntered(creature, isToken: true);
        FinishCreatureTokenBatch(extraFood, creature.Tapped);
    }

    /// <summary>Completes entry for a creature token batch and applies its supported replacements.</summary>
    internal void CreatureTokensEntered(IReadOnlyList<Permanent> creatures, int extraFood)
    {
        foreach (Permanent creature in creatures)
        {
            QueueCreatureEntered(creature, isToken: true);
        }

        FinishCreatureTokenBatch(extraFood);
    }

    /// <summary>Publishes the completed batch after its tokens and replacement Food are placed.</summary>
    internal void FinishCreatureTokenBatch(int extraFood, bool tapped = false)
    {
        MakeTokens(GoldfishTokenType.Food, extraFood, tapped: tapped, applyTook: false, reportBatch: false);
        if (HasTokenBatchEvents)
        {
            QueueTrigger(GoldfishCard.Trigger.TokenBatchEntered);
        }

        ResolveTriggers();
    }

    /// <summary>Creates Clues for the requested investigations and applies their creation events.</summary>
    internal void Investigate(int count)
    {
        if (count <= 1 || (!_hasAnyTokenEvents && !_hasTokenEvents && !_hasOtherPermanentEntryEvents && !HasTokenBatchEvents
            && TookFoodReplacementCount == 0))
        {
            MakeTokens(GoldfishTokenType.Clue, count);
            return;
        }

        if (_triggers?.IsResolving != true)
        {
            InvestigateSeparately(count);
            return;
        }

        // Queued reactions cannot resolve here. The new artifact tokens cannot be
        // listeners, counter targets, or replacement sources during these investigations.
        _investigationSnapshot = new InvestigationSnapshot(CountTookFoodReplacements(), CountManufactorReplacements(), CountBilboReplacements(),
            Board.Where(source => !source.Land && source.Card.Effects.Count > 0).ToArray(),
            Board.Where(source => source.Creature && !source.Removed).ToArray());
        try
        {
            InvestigateSeparately(count);
        }
        finally
        {
            _investigationSnapshot = null;
        }
    }

    /// <summary>Processes each investigation as its own token creation event.</summary>
    private void InvestigateSeparately(int count)
    {
        for (int i = 0; i < count && !Driver.Finished; i++)
        {
            MakeTokens(GoldfishTokenType.Clue, 1);
        }
    }

    /// <summary>Pays the bounded Took and Vending line's Food sacrifice cost.</summary>
    internal bool TryPayTookVendingFood(int count) => TryPayFoodForDraw(count, 1, vendingProof: true);

    /// <summary>Reserves the full draw while the Food sacrifice triggers resolve.</summary>
    internal bool TryPayFoodForDraw(int count, int draws, bool vendingProof = false)
    {
        if (count <= 0 || draws <= 0 || !CanDrawOptionally(draws))
        {
            return false;
        }
        bool previous = _applyTookVendingFoodReplacement;
        _applyTookVendingFoodReplacement = vendingProof;
        _reservedDraws += draws;
        try
        {
            bool paid = TrySacrificeTokens(GoldfishTokenType.Food, count);
            if (paid && Driver is TableGame.Seat { Game.StackPilot: { } stack })
            {
                // Keep the Food replacement and reserved draw active through the sacrifice triggers.
                stack.FinishModelAction();
            }
            return paid;
        }
        finally
        {
            _applyTookVendingFoodReplacement = previous;
            _reservedDraws -= draws;
        }
    }
}
