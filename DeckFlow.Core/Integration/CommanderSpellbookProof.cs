namespace DeckFlow.Core.Integration;

/// <summary>Evidence from a proof-mode Spellbook lookup.</summary>
public sealed record CommanderSpellbookProof
{
    /// <summary>The lowercase SHA-256 hash of the outbound request body.</summary>
    public required string RequestHash { get; init; }

    /// <summary>The names, zones, and quantities sent to Spellbook.</summary>
    public required IReadOnlyList<SpellbookSubmittedCard> Submission { get; init; }

    /// <summary>Whether all entries were sent with their quantities and zones.</summary>
    public required bool HasFullCoverage { get; init; }

    /// <summary>The reason submission coverage is incomplete, when applicable.</summary>
    public SpellbookSubmissionFailure? CoverageFailure { get; init; }

    /// <summary>Whether the included bucket was fully examined without gaps.</summary>
    public required SpellbookScanState ScanState { get; init; }

    /// <summary>The distinct reasons the included scan is incomplete.</summary>
    public required IReadOnlyList<SpellbookScanFailure> ScanFailures { get; init; }

    /// <summary>Every candidate and its matching target index.</summary>
    public required IReadOnlyList<SpellbookProofCandidate> Candidates { get; init; }
}
