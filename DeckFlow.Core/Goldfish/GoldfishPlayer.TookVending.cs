namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private bool _applyTookVendingFoodReplacement;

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
