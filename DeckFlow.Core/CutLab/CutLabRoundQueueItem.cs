namespace DeckFlow.Core.CutLab;

/// <summary>One ordered proposal candidate emitted by the round engine.</summary>
/// <param name="CardName">Display card name to propose next.</param>
/// <param name="RoundKey">Stable round key for restore and decision logging.</param>
/// <param name="RoundLabel">Fixed UI banner copy for the round.</param>
/// <param name="FindingCount">Number of discriminating findings attached to this card.</param>
/// <param name="DiscriminatingFindingKinds">Distinct discriminating finding kinds used for evidence chips.</param>
/// <param name="CheckedCommanderThemesAvailable">Whether checked commander theme data was available for round copy.</param>
/// <param name="PlanSignalAvailable">Whether plan affinity can distinguish non-infrastructure cards. The default true selects the sentence mentioning off-plan and preserves compilation for callers that omit this argument.</param>
public sealed record CutLabRoundQueueItem(
    string CardName,
    string RoundKey,
    string RoundLabel,
    int FindingCount,
    IReadOnlyList<CutLabFindingKind> DiscriminatingFindingKinds,
    bool CheckedCommanderThemesAvailable = false,
    bool PlanSignalAvailable = true)
{
    /// <summary>Card-specific reason it was classified in the infrastructure round, if available.</summary>
    public string? InfrastructureReason { get; init; }

    /// <summary>Server-authored evidence sentence for this proposal.</summary>
    public string FindingSummary => RoundKey switch
    {
        CutLabCutRoundEngine.InfrastructureKey => InfrastructureReason ?? "Consider mana base and staples after other cut candidates.",
        _ when FindingCount > 0 => $"Flagged by {FindingCount} finding kind(s):",
        CutLabCutRoundEngine.Round2Key when !CheckedCommanderThemesAvailable && PlanSignalAvailable =>
            "No structural finding flags this card, but it is off your plan.",
        _ => "No structural finding flags this card — it's a preference call.",
    };
}
