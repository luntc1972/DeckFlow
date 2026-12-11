namespace DeckFlow.Core.Agent;

/// <summary>
/// Source provenance; remote response identity is not a claimed dataset version.
/// </summary>
public sealed record AgentSourceFingerprint
{
    /// <summary>Configured source identity, with no credentials.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Local source content fingerprint, where available.</summary>
    public string? LocalContentHash { get; init; }

    /// <summary>Known local version, where available.</summary>
    public string? LocalVersion { get; init; }

    /// <summary>Credential-free configured endpoint identity.</summary>
    public string? RemoteEndpoint { get; init; }

    /// <summary>Remote response fingerprint.</summary>
    public string? ResponseHash { get; init; }

    /// <summary>Remote response observation time.</summary>
    public DateTimeOffset? ResponseObservedAt { get; init; }
}
