namespace DeckFlow.Core.CutLab;

/// <summary>The full structural-finding result plus source-availability flags.</summary>
/// <param name="Findings">Triggered findings in deterministic display order.</param>
/// <param name="ComboDataAvailable">Whether combo lookup succeeded for this run.</param>
/// <param name="CategoryDataAvailable">Whether category lookup succeeded for this run.</param>
public sealed record CutLabStructuralFindingsResult(
    IReadOnlyList<CutLabFinding> Findings,
    bool ComboDataAvailable,
    bool CategoryDataAvailable);
