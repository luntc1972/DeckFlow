namespace DeckFlow.Core.Agent;

/// <summary>Proof result for one sealed package.</summary>
public sealed record AgentSpellbookPackageResult
{
    /// <summary>ID of the sealed package.</summary>
    public string PackageId { get; init; } = string.Empty;

    /// <summary>Result established by the scan and coverage.</summary>
    public AgentSpellbookPackageStatus Status { get; init; }

    /// <summary>Reason the package is unsupported.</summary>
    public AgentSpellbookPackageReason? Reason { get; init; }

    /// <summary>Up to three qualifying variant rows in ordinal variant ID order.</summary>
    public IReadOnlyList<AgentComboPath> Witnesses { get; init; } = [];
}
