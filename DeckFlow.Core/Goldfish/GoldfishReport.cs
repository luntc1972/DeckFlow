namespace DeckFlow.Core.Goldfish;

/// <summary>Solo results and bracket comparisons for one Commander deck.</summary>
public sealed class GoldfishReport
{
    /// <summary>Digest of the effective card rule selection.</summary>
    public string CardRulesHash { get; init; } = GoldfishCardRules.Default.Hash;

    /// <summary>Bundles simulation outcomes and model coverage for presentation.</summary>
    internal GoldfishReport(PodResult solo, PodResult[] pods, IReadOnlyList<string> unmodelledCardNames, GoldfishCoverage coverage,
        PodResult[]? pacePods = null, int rivalDelay = 0, PodArchetype[]? pod = null)
    {
        Solo = solo;
        Pods = Array.AsReadOnly(pods);
        UnmodelledCardNames = unmodelledCardNames;
        Coverage = coverage;
        PacePods = Array.AsReadOnly(pacePods ?? []);
        RivalDelay = rivalDelay;
        Pod = pod is null ? null : Array.AsReadOnly(pod);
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

    /// <summary>The requested opponent lineup, or null when drawn from bracket odds.</summary>
    public IReadOnlyList<PodArchetype>? Pod { get; }

    internal const string DefaultAssumptions =
        "Bracket 5 models a cEDH-leaning table. Opponents are timers with answers, not real decks. Aggro deals damage early, combo tries to win first and deals little damage, control wins later and holds more answers, and midrange sits between them. "
        + "A win rate with one opponent type present also reflects the other two opponents. Combo prerequisites beyond "
        + "holding, playing and paying for pieces are unchecked, so combo results are optimistic. Infinite mill, "
        + "combat and turns count as wins. Stax, graveyard recursion, extra turns, extra combats and activated "
        + "abilities beyond mana are outside the model. Drawing the whole deck with unlimited mana counts as a win. Use win rates to compare decks and brackets. Individual pods can depart from these rates.";

    /// <summary>Assumptions available to consumers that present the results.</summary>
    public string Assumptions { get; internal init; } = DefaultAssumptions;

    /// <summary>Deck health measured in separate solo games, when requested.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public GoldfishHealth? Health { get; init; }
    /// <summary>Win rates for the low and high scenarios, when run.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GoldfishScenarios>? Scenarios { get; init; }

    /// <summary>Practice results and fresh comparisons when learned play was requested.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GoldfishLearnReport>? LearnedPlay { get; init; }
}
