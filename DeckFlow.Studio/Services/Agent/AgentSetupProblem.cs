namespace DeckFlow.Studio.Services.Agent;

/// <summary>A setup problem and its corrective action.</summary>
/// <param name="Kind">The kind of problem found.</param>
/// <param name="FixStep">The action that addresses the problem.</param>
public sealed record AgentSetupProblem(AgentSetupProblemKind Kind, string FixStep)
{
    internal const string RunRootInstruction = @"Set MTG_DATA_DIR to an existing plain folder on a local NTFS drive outside any Git worktree, with no links or junctions in its path, such as %LOCALAPPDATA%\DeckFlow. The run store adds agent-runs under it. Use the same value for launch.sh.";

    internal bool IsRunRootProblem => Kind is AgentSetupProblemKind.RunRootNotSet or AgentSetupProblemKind.RunRootInvalid
        or AgentSetupProblemKind.RunRootInsideGitWorktree or AgentSetupProblemKind.RunRootLinked or AgentSetupProblemKind.UnsupportedVolume;

    internal string? RunRootCause { get; init; }

    internal static AgentSetupProblem ForRunRoot(AgentSetupProblemKind kind, string cause) =>
        new(kind, $"{cause} {RunRootInstruction}") { RunRootCause = cause };
}
