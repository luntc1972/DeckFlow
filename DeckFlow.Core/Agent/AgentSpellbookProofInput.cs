namespace DeckFlow.Core.Agent;

/// <summary>Inputs for projecting proof from a Spellbook observation.</summary>
public sealed record AgentSpellbookProofInput
{
    /// <summary>Hash of the provider request.</summary>
    public string RequestHash { get; init; } = string.Empty;

    /// <summary>Reason the submitted board does not match the deck revision.</summary>
    public AgentSpellbookCoverageReason? CoverageReason { get; init; }

    /// <summary>Completeness of the provider scan.</summary>
    public AgentSpellbookScan Scan { get; init; }

    /// <summary>Reasons the scan was incomplete.</summary>
    public IReadOnlyList<AgentSpellbookScanReason> ScanReasons { get; init; } = [];

    /// <summary>Rows already bound to card IDs and associated with sealed packages.</summary>
    public IReadOnlyList<AgentSpellbookCandidate> Candidates { get; init; } = [];
}
