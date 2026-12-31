using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>The current deck and its prepared variants.</summary>
/// <param name="Current">Deck before applying any swaps.</param>
/// <param name="Variants">Each independently prepared alternate deck.</param>
/// <param name="Warnings">Warnings from resolving the source deck.</param>
public sealed record PreparedSwapTest(PreparedVariant Current, IReadOnlyList<PreparedVariant> Variants,
    IReadOnlyList<string> Warnings)
{
    /// <summary>Distinct official names of incoming cards known to be illegal in Commander, in order of first use.</summary>
    public IReadOnlyList<string> IllegalIncoming { get; init; } = [];

    /// <summary>Distinct official names of incoming cards with unknown Commander legality, in order of first use.</summary>
    public IReadOnlyList<string> UnknownLegalityIncoming { get; init; } = [];

    /// <summary>Applies readings and returns the updated decks and distinct application warnings.</summary>
    /// <param name="readings">Readings for the current deck followed by each variant in order.</param>
    /// <exception cref="ArgumentException">The number of readings does not match the number of decks.</exception>
    public (PreparedSwapTest Prepared, IReadOnlyList<string> Warnings) ApplyReadings(
        IReadOnlyList<GoldfishReadingResult> readings)
    {
        if (readings.Count != Variants.Count + 1)
        {
            throw new ArgumentException("Provide one reading for the current deck and each variant.", nameof(readings));
        }

        var decks = Variants.Select(variant => variant.Deck).Prepend(Current.Deck);
        var applied = decks.Select((deck, index) => GoldfishReadingApplicator.Apply(deck, readings[index])).ToArray();
        var prepared = this with
        {
            Current = Current with { Deck = applied[0].Deck },
            Variants = Variants.Select((variant, index) => variant with { Deck = applied[index + 1].Deck }).ToArray(),
        };
        return (prepared, applied.SelectMany(result => result.Warnings).Distinct().ToArray());
    }
}
