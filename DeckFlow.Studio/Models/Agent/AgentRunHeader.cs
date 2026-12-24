using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>Run information shared across the workspace.</summary>
/// <param name="RunId">The run identifier.</param>
/// <param name="DisplayName">The run name.</param>
/// <param name="Commanders">The commander names.</param>
/// <param name="Mode">The run mode.</param>
/// <param name="CurrentRevisionLabel">The current revision label.</param>
/// <param name="CardCount">The current card count.</param>
/// <param name="TargetCardCount">The target card count, when available.</param>
/// <param name="State">The display state of the run.</param>
/// <param name="KnowledgeSource">The knowledge source label.</param>
/// <param name="AutonomyLabel">The autonomy label.</param>
/// <param name="CandidatePool">The sealed candidate pool mode.</param>
public sealed record AgentRunHeader(
    string RunId,
    string DisplayName,
    IReadOnlyList<string> Commanders,
    AgentMode Mode,
    string CurrentRevisionLabel,
    int CardCount,
    int? TargetCardCount,
    string State,
    string KnowledgeSource,
    string AutonomyLabel,
    AgentPoolMode CandidatePool)
{
    /// <summary>Gets the run deadline when known.</summary>
    public DateTimeOffset? Deadline { get; init; }

    /// <summary>Gets the reported run state when known.</summary>
    public AgentWorkbenchRunState? RunState { get; init; }
}
