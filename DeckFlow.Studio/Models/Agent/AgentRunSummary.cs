using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>Run metadata for the library.</summary>
/// <param name="RunId">The run identifier.</param>
/// <param name="DisplayName">The run name.</param>
/// <param name="Commanders">The commander names.</param>
/// <param name="Mode">The run mode.</param>
/// <param name="CurrentRevisionLabel">The current revision label.</param>
/// <param name="State">The display state of the run.</param>
/// <param name="LastActivity">The most recent activity timestamp.</param>
public sealed record AgentRunSummary(
    string RunId,
    string DisplayName,
    IReadOnlyList<string> Commanders,
    AgentMode Mode,
    string CurrentRevisionLabel,
    string State,
    DateTimeOffset LastActivity)
{
    /// <summary>Optional display text for the last activity timestamp.</summary>
    public string? LastActivityLabel { get; init; }

    /// <summary>The time of the last successful read when the latest read failed.</summary>
    public DateTimeOffset? StaleSince { get; init; }
}
