namespace DeckFlow.Core.Agent;

/// <summary>
/// Explicit permission for a configured provider and permitted outbound fields.
/// </summary>
public sealed record AgentProviderPermission
{
    /// <summary>Named provider.</summary>
    public AgentProvider Provider { get; init; }

    /// <summary>Allowed outbound data; deck identifiers and comments are not permitted fields.</summary>
    public IReadOnlyList<AgentProviderData> AllowedData { get; init; } = Array.Empty<AgentProviderData>();

    /// <summary>User-approved local paths only; never arbitrary URLs.</summary>
    public IReadOnlyList<string> ApprovedLocalPaths { get; init; } = Array.Empty<string>();
}
