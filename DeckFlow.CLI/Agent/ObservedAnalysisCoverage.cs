namespace DeckFlow.CLI.Agent;

/// <summary>Coverage of the included-combo lookup and current-deck card resolution used for scoring.</summary>
public sealed record ObservedAnalysisCoverage(
    string ComboData,
    string CardResolution,
    int? ResolvedCardCount,
    int? RequiredCardCount,
    bool Provisional,
    IReadOnlyList<string> ReasonCodes);
