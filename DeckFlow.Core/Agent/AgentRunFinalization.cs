using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>The persisted result of finalizing a run.</summary>
public sealed record AgentRunFinalization
{
    /// <summary>Gets the revision selected for delivery.</summary>
    public required Guid SelectedRevisionId { get; init; }

    /// <summary>Gets the selected revision's deck hash.</summary>
    public required string DeckHash { get; init; }

    /// <summary>Gets the time the run was finalized.</summary>
    public required DateTimeOffset FinalizedAt { get; init; }

    /// <summary>Gets the evidence ID used to verify required Spellbook packages at finalization.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PackageEvidenceId { get; init; }
}
