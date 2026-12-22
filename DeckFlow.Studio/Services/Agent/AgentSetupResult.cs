using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>The outcome of checking the Workbench setup.</summary>
/// <param name="Problems">The problems found during the check.</param>
/// <param name="RunRootDisplay">The run root to display.</param>
/// <param name="VolumeLabel">A description of the volume or why it was not checked.</param>
/// <param name="Volume">The volume classification, if checked.</param>
/// <param name="Cli">The CLI location and its source.</param>
/// <param name="CheckedAt">The time of the check.</param>
public sealed record AgentSetupResult(
    IReadOnlyList<AgentSetupProblem> Problems,
    string RunRootDisplay,
    string VolumeLabel,
    AgentRunRootVolume? Volume,
    AgentCliLocation Cli,
    DateTimeOffset CheckedAt)
{
    /// <summary>The supported Workbench setup.</summary>
    public const string SupportedTopology = "Supported setup: DeckFlow Studio on Windows, the agent's launch.sh session in WSL driving the Windows DeckFlow CLI, and a run root on a local NTFS drive outside any Git worktree.";

    /// <summary>The location of the Workbench setup guide.</summary>
    public const string SetupGuide = "docs/agent-deckbuilding.md, section \"Agent Workbench in Studio (Windows)\"";

    /// <summary>Whether the check found no setup problems.</summary>
    public bool IsReady => Problems.Count == 0;
}
