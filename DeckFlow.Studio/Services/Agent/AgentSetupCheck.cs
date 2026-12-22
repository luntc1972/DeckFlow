using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Checks the host, run root, and CLI location without running the CLI.</summary>
internal sealed class AgentSetupCheck(
    IAgentHostEnvironment host,
    IAgentRunRootProbe probe,
    AgentCliLocator locator,
    TimeProvider timeProvider) : IAgentSetupCheck
{
    private const string ChooseRunRoot = @"Set MTG_DATA_DIR to an existing folder on a local NTFS drive outside any Git worktree, such as %LOCALAPPDATA%\DeckFlow. The run store adds agent-runs under it. Use the same value for launch.sh.";

    private readonly Func<string, bool> _hasReparsePointComponent = AgentRunRootRules.HasReparsePointComponent;

    internal AgentSetupCheck(
        IAgentHostEnvironment host,
        IAgentRunRootProbe probe,
        AgentCliLocator locator,
        TimeProvider timeProvider,
        Func<string, bool> hasReparsePointComponent)
        : this(host, probe, locator, timeProvider)
    {
        _hasReparsePointComponent = hasReparsePointComponent;
    }

    /// <inheritdoc />
    public AgentSetupResult Check()
    {
        var problems = new List<AgentSetupProblem>();
        if (!host.IsWindows)
        {
            problems.Add(new(AgentSetupProblemKind.UnsupportedHost, "Run DeckFlow Studio on Windows."));
        }

        var configuredRoot = host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable);
        var (runRootDisplay, volumeLabel, volume) = CheckRunRoot(configuredRoot, problems);

        var cli = locator.Locate();
        if (!cli.IsUsable)
        {
            problems.Add(new(AgentSetupProblemKind.CliNotUsable,
                $"{cli.Problem} Publish Studio with scripts/publish-studio.ps1, or set AgentWorkbench:CliPath to the full path of DeckFlow.CLI.exe."));
        }

        return new AgentSetupResult(problems.AsReadOnly(), runRootDisplay, volumeLabel, volume, cli, timeProvider.GetUtcNow());
    }

    private (string Display, string VolumeLabel, AgentRunRootVolume? Volume) CheckRunRoot(
        string? configuredRoot,
        List<AgentSetupProblem> problems)
    {
        const string unusableRootVolumeLabel = "not checked (run root not usable)";
        if (string.IsNullOrWhiteSpace(configuredRoot))
        {
            problems.Add(new(AgentSetupProblemKind.RunRootNotSet, ChooseRunRoot));
            return ("not set", "not checked (no run root)", null);
        }

        var normalizedRoot = AgentRunRootRules.Normalize(configuredRoot);
        if (normalizedRoot is null)
        {
            problems.Add(new(AgentSetupProblemKind.RunRootInvalid, ChooseRunRoot));
            return (configuredRoot, unusableRootVolumeLabel, null);
        }

        if (AgentRunRootRules.HasGitAncestor(normalizedRoot))
        {
            problems.Add(new(AgentSetupProblemKind.RunRootInsideGitWorktree, ChooseRunRoot));
        }

        try
        {
            if (_hasReparsePointComponent(normalizedRoot))
            {
                problems.Add(new(AgentSetupProblemKind.RunRootLinked,
                    "A folder in the MTG_DATA_DIR path is a link or junction. Set MTG_DATA_DIR to a plain folder with no links or junctions in its path."));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add(new(AgentSetupProblemKind.RunRootInvalid,
                $"The run root could not be inspected. {ChooseRunRoot}"));
            return (normalizedRoot, unusableRootVolumeLabel, null);
        }

        var volume = probe.GetVolume(normalizedRoot);
        if (!AgentRunRootRules.IsAcceptedVolume(volume) || volume != AgentRunRootVolume.LocalFixedNtfs)
        {
            problems.Add(new(AgentSetupProblemKind.UnsupportedVolume, ChooseRunRoot));
        }

        var volumeLabel = volume switch
        {
            AgentRunRootVolume.LocalFixedNtfs => "local fixed NTFS drive",
            AgentRunRootVolume.NonNtfs => "fixed drive that is not NTFS",
            AgentRunRootVolume.Network => "network drive",
            AgentRunRootVolume.LocalLinux => "Linux file system",
            _ => "unknown or removable drive"
        };
        return (normalizedRoot, volumeLabel, volume);
    }
}
