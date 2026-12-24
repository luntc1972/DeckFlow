namespace DeckFlow.Core.Goldfish;

/// <summary>Solo results and bracket comparisons for one Commander deck.</summary>
public sealed class GoldfishReport
{
    internal GoldfishReport(PodResult solo, PodResult[] pods, IReadOnlyList<string> unmodelledCardNames, GoldfishCoverage coverage,
        PodResult[]? pacePods = null, int rivalDelay = 0)
    {
        Solo = solo;
        Pods = Array.AsReadOnly(pods);
        UnmodelledCardNames = unmodelledCardNames;
        Coverage = coverage;
        PacePods = Array.AsReadOnly(pacePods ?? []);
        RivalDelay = rivalDelay;
    }

    /// <summary>Results against three passive opponents.</summary>
    public PodResult Solo { get; }

    /// <summary>Results in the requested bracket order.</summary>
    public IReadOnlyList<PodResult> Pods { get; }

    /// <summary>Bracket results at delays of 2 and 4 when no delay was specified.</summary>
    public IReadOnlyList<PodResult> PacePods { get; }

    /// <summary>Turns added to rival win attempts in the main bracket results.</summary>
    public int RivalDelay { get; }

    /// <summary>Names of cards without a supported profile.</summary>
    public IReadOnlyList<string> UnmodelledCardNames { get; }

    /// <summary>Oracle reading coverage for the simulated deck.</summary>
    public GoldfishCoverage Coverage { get; }

    /// <summary>Code-only win rates and AI readings when readings are in force.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoldfishReadingComparison? ReadingComparison { get; internal set; }

    /// <summary>Assumptions available to consumers that present the results.</summary>
    public string Assumptions { get; internal init; } =
        "Bracket 5 models a cEDH-leaning table. Rivals are timers with answers. Combo prerequisites beyond "
        + "holding, playing and paying for pieces are unchecked, so combo results are optimistic. Infinite mill, "
        + "combat and turns count as wins. Stax, graveyard recursion, extra turns, extra combats and activated "
        + "abilities beyond mana are outside the model. Drawing the whole deck with unlimited mana counts as a win. Use win rates to compare decks and brackets. Individual pods can depart from these rates.";
}
