namespace DeckFlow.Web.Services.Goldfish;

/// <summary>The current deck and its prepared variants.</summary>
/// <param name="Current">Deck before applying any swaps.</param>
/// <param name="Variants">Each independently prepared alternate deck.</param>
/// <param name="Warnings">Warnings from resolving the source deck.</param>
public sealed record PreparedSwapTest(PreparedVariant Current, IReadOnlyList<PreparedVariant> Variants,
    IReadOnlyList<string> Warnings);
