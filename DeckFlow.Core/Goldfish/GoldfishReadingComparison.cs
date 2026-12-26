namespace DeckFlow.Core.Goldfish;

/// <summary>Matched code-only win rates and the AI readings used by a simulation.</summary>
/// <param name="SoloWinRateWithoutReadings">Solo win rate using code-read effects.</param>
/// <param name="PodWinRatesWithoutReadings">Win rates using code-read effects in requested bracket order.</param>
/// <param name="AppliedReadings">Plain-language descriptions of every reading in force.</param>
/// <param name="AiReadCards">Card names with one or more readings in force.</param>
/// <param name="CodeReadFullCopies">Fully code-read nonland copies with no AI readings.</param>
public sealed record GoldfishReadingComparison(
    double SoloWinRateWithoutReadings,
    IReadOnlyList<double> PodWinRatesWithoutReadings,
    IReadOnlyList<string> AppliedReadings,
    IReadOnlyList<string> AiReadCards,
    int CodeReadFullCopies)
{
    /// <summary>Nonland copies with at least one approximate interpretation.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AiApproximateCopies { get; init; }
}
