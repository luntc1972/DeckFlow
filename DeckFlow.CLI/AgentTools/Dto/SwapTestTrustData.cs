using DeckFlow.Core.Goldfish;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestTrustData(PreparedSwapTest prepared)
{
    public IReadOnlyList<GoldfishCombo> SupportedCombos { get; } = prepared.Current.Deck.Combos;
    public IReadOnlyList<GoldfishSkippedCombo> SkippedCombos { get; } = prepared.Current.SkippedCombos;
    public GoldfishCoverage Coverage { get; } = prepared.Current.Deck.Coverage;

    public IReadOnlyList<SwapTestCardReadingData> SwappedCards { get; } = prepared.Variants.SelectMany(variant =>
        variant.Swaps.SelectMany(swap => new[]
        {
            FindCard(prepared.Current.Deck, swap.Out),
            FindCard(variant.Deck, swap.In),
        })).DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
        .Select(card => new SwapTestCardReadingData(card)).ToArray();

    private static GoldfishCard FindCard(GoldfishDeck deck, string name) =>
        deck.Commanders.Concat(deck.Library).First(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase));
}
