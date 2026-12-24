namespace DeckFlow.Core.Agent;

/// <summary>Describes the package check at the time the preview was planned.</summary>
/// <param name="Status">The current verification status.</param>
/// <param name="Diagnostic">A sanitized diagnostic suitable for command output.</param>
/// <param name="Reason">The applicable verification reason, if one exists.</param>
/// <param name="CoverageReason">The Spellbook coverage reason for non-exact coverage.</param>
/// <param name="ScanReasons">The Spellbook scan reasons for an incomplete scan.</param>
public sealed record AgentPackageVerification(
    AgentPackageVerificationStatus Status,
    string Diagnostic,
    AgentPackageVerificationReason? Reason = null,
    AgentSpellbookCoverageReason? CoverageReason = null,
    IReadOnlyList<AgentSpellbookScanReason>? ScanReasons = null);
