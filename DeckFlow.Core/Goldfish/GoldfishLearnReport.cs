namespace DeckFlow.Core.Goldfish;

/// <summary>Learned play and fresh comparisons for one bracket.</summary>
/// <param name="Bracket">The bracket the policy was trained for.</param>
/// <param name="Score">The outcome used during practice.</param>
/// <param name="UsableSamples">Samples used in each attempted round, in order.</param>
/// <param name="RoundsKept">The number of rounds that improved the choosing score.</param>
/// <param name="Comparison">Fresh games at this bracket.</param>
/// <param name="SoloComparison">Fresh games without rivals using the bracket 3 policy, when applicable.</param>
/// <param name="HelpfulCards">Cards with a positive estimated gain over holding, grouped by threat.</param>
/// <param name="FrequentChanges">The most common changes observed in the fresh bracket games.</param>
/// <param name="Summary">Whether the fresh comparison showed an improvement.</param>
public sealed record GoldfishLearnReport(int Bracket, string Score, IReadOnlyList<int> UsableSamples,
    int RoundsKept, GoldfishLearnComparison Comparison,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    GoldfishLearnComparison? SoloComparison,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? HelpfulCards,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<GoldfishLearnChange>? FrequentChanges,
    string Summary)
{
    /// <summary>How the simulator handles cards it cannot fully read.</summary>
    public string CardReadingNote => "Cards the simulator cannot read are valued only for what it does read.";
}
