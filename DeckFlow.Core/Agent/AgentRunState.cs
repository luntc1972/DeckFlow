using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Authoritative, versioned state for a single agent run.</summary>
public sealed record AgentRunState
{
    /// <summary>The schema version of the persisted state.</summary>
    [JsonRequired]
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The generated run identifier.</summary>
    public required Guid RunId { get; init; }

    /// <summary>The sealed specification that governs the run.</summary>
    public required AgentRunSpec RunSpec { get; init; }

    /// <summary>The currently selected deck revision.</summary>
    public required Guid CurrentRevisionId { get; init; }

    /// <summary>Lowercase SHA-256 hashes of immutable JSON blobs referenced by this commit.</summary>
    [JsonRequired]
    public IReadOnlyList<string> BlobHashes { get; init; } = Array.Empty<string>();

    /// <summary>The time of the last successful state commit.</summary>
    [JsonRequired]
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Reserved for additional versioned runtime state.</summary>
    public JsonElement? Runtime { get; init; }
}
