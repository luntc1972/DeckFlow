using System.Text.Json;

namespace DeckFlow.Core.Agent;

/// <summary>Bounded proof for required packages in a Spellbook observation.</summary>
public sealed record AgentSpellbookProof
{
    /// <summary>Version of the proof projection.</summary>
    public int ProjectionVersion { get; init; } = CurrentProjectionVersion;

    /// <summary>Hash of the provider request.</summary>
    public string RequestHash { get; init; } = string.Empty;

    /// <summary>How closely the request covered the deck revision.</summary>
    public AgentSpellbookCoverage Coverage { get; init; }

    /// <summary>Reason coverage is unsupported.</summary>
    public AgentSpellbookCoverageReason? CoverageReason { get; init; }

    /// <summary>Completeness of the provider scan.</summary>
    public AgentSpellbookScan Scan { get; init; }

    /// <summary>Distinct scan reasons in enum order.</summary>
    public IReadOnlyList<AgentSpellbookScanReason> ScanReasons { get; init; } = [];

    /// <summary>Results in ordinal package ID order.</summary>
    public IReadOnlyList<AgentSpellbookPackageResult> PackageResults { get; init; } = [];

    /// <summary>Lowercase SHA-256 hash of the other proof fields.</summary>
    public string ProofHash { get; init; } = string.Empty;

    /// <summary>Current version of the proof projection.</summary>
    public const int CurrentProjectionVersion = 1;

    /// <summary>Determines whether a package evidence envelope is eligible for a new attach.</summary>
    public static bool IsEligibleForAttach(AgentEvidence<AgentComboInventory> evidence) =>
        !string.IsNullOrWhiteSpace(evidence.DeckHash)
        && evidence.Result?.Proof is
        {
            ProjectionVersion: CurrentProjectionVersion,
            Coverage: AgentSpellbookCoverage.Exact
        } proof && string.Equals(proof.ProofHash, proof.ComputeHash(), StringComparison.Ordinal);

    internal string ComputeHash() => AgentHash.Sha256(JsonSerializer.SerializeToUtf8Bytes(new
    {
        ProjectionVersion,
        RequestHash,
        Coverage,
        CoverageReason,
        Scan,
        ScanReasons,
        PackageResults
    }, AgentRunStore.JsonOptions));
}
