namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private bool _applyTookVendingFoodReplacement;

    // This bounded line already reserves draws for Took's mandatory activations.
    internal bool CanDrawOptionally(int count) => !_applyTookVendingFoodReplacement && Library.Length >= count;

    internal bool TryPayTookVendingFood(int count)
    {
        _applyTookVendingFoodReplacement = true;
        try
        {
            return TrySacrificeTokens(GoldfishTokenType.Food, count);
        }
        finally
        {
            _applyTookVendingFoodReplacement = false;
        }
    }
}
