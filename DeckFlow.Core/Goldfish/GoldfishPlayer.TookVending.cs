namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private readonly bool _hasTookFoodReplacement;
    private bool _applyTookVendingFoodReplacement;
    private bool _reserveTookDraw;

    // This bounded line already reserves draws for Took's mandatory activations.
    internal bool CanDrawOptionally(int count) => !_applyTookVendingFoodReplacement
        && Library.Length >= count + (_reserveTookDraw ? 1 : 0);

    internal int TookFoodReplacementCount => _hasTookFoodReplacement ? Board.Count(source => !source.Removed
        && source.Card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.ReplaceTokenWithAdditionalFood
            && source.IsActive(effect))) : 0;

    internal void CreatureTokenEntered(Permanent creature, int extraFood)
    {
        QueueCreatureEntered(creature, isToken: true);
        FinishCreatureTokenBatch(extraFood, creature.Tapped);
    }

    internal void CreatureTokensEntered(IReadOnlyList<Permanent> creatures, int extraFood)
    {
        foreach (Permanent creature in creatures)
        {
            QueueCreatureEntered(creature, isToken: true);
        }

        FinishCreatureTokenBatch(extraFood);
    }

    internal void FinishCreatureTokenBatch(int extraFood, bool tapped = false)
    {
        MakeTokens(GoldfishTokenType.Food, extraFood, tapped: tapped, applyTook: false, reportBatch: false);
        if (HasTokenBatchEvents)
        {
            QueueTrigger(GoldfishCard.Trigger.TokenBatchEntered);
        }

        ResolveTriggers();
    }

    internal void Investigate(int count)
    {
        if (TookFoodReplacementCount == 0)
        {
            MakeTokens(GoldfishTokenType.Clue, count);
            return;
        }

        for (int i = 0; i < count && !Driver.Finished; i++)
        {
            MakeTokens(GoldfishTokenType.Clue, 1);
        }
    }

    internal bool TryPayTookVendingFood(int count) => TryPayTookFood(count, vendingProof: true);

    internal bool TryPayTookFood(int count, bool vendingProof = false)
    {
        _applyTookVendingFoodReplacement = vendingProof;
        _reserveTookDraw = true;
        try
        {
            return TrySacrificeTokens(GoldfishTokenType.Food, count);
        }
        finally
        {
            _applyTookVendingFoodReplacement = false;
            _reserveTookDraw = false;
        }
    }
}
