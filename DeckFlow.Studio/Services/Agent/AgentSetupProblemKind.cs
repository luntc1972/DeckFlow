namespace DeckFlow.Studio.Services.Agent;

/// <summary>Identifies a Workbench setup problem.</summary>
public enum AgentSetupProblemKind
{
    /// <summary>Studio is running on an unsupported host.</summary>
    UnsupportedHost,

    /// <summary>The run root environment variable is missing or blank.</summary>
    RunRootNotSet,

    /// <summary>The configured run root is invalid or could not be inspected.</summary>
    RunRootInvalid,

    /// <summary>The run root is inside a Git worktree.</summary>
    RunRootInsideGitWorktree,

    /// <summary>A run root path component is a link or junction.</summary>
    RunRootLinked,

    /// <summary>The run root is on an unsupported volume.</summary>
    UnsupportedVolume,

    /// <summary>The CLI executable could not be located.</summary>
    CliNotUsable
}
