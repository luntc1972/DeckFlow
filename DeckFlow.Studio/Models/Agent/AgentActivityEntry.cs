namespace DeckFlow.Studio.Models.Agent;

/// <summary>An operation observed by the workbench.</summary>
public sealed record AgentActivityEntry
{
    /// <summary>The operation name.</summary>
    public string Operation { get; init; } = "";

    /// <summary>The display state.</summary>
    public string State { get; init; } = "";

    /// <summary>The operation start time.</summary>
    public DateTimeOffset Time { get; init; }

    /// <summary>Optional display text for the activity timestamp.</summary>
    public string? TimeLabel { get; init; }

    /// <summary>The operation outcome.</summary>
    public string? Outcome { get; init; }
}
