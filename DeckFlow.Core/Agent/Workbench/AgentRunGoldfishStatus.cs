namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Reports the validity of the sealed goldfish settings.</summary>
public sealed record AgentRunGoldfishStatus
{
    /// <summary>Gets whether the settings are valid.</summary>
    public bool IsValid { get; init; }

    /// <summary>Gets the rejected parameter name and reason when invalid.</summary>
    public AgentGoldfishSettingsRejection? Rejection { get; init; }
}
