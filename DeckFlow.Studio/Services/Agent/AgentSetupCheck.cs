using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Checks the host, run root, and CLI location without running the CLI.</summary>
internal sealed class AgentSetupCheck(
    IAgentHostEnvironment host,
    IAgentRunRootProbe probe,
    AgentCliLocator locator,
    TimeProvider timeProvider) : IAgentSetupCheck
{
    private readonly Func<string, bool> _hasReparsePointComponent = AgentRunRootRules.HasReparsePointComponent;
    private readonly Func<string, FileAttributes?> _getRootAttributes = GetRootAttributes;

    internal AgentSetupCheck(
        IAgentHostEnvironment host,
        IAgentRunRootProbe probe,
        AgentCliLocator locator,
        TimeProvider timeProvider,
        Func<string, bool> hasReparsePointComponent,
        Func<string, FileAttributes?>? getRootAttributes)
        : this(host, probe, locator, timeProvider)
    {
        _hasReparsePointComponent = hasReparsePointComponent;
        _getRootAttributes = getRootAttributes ?? GetRootAttributes;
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

    private static FileAttributes? GetRootAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private (string Display, string VolumeLabel, AgentRunRootVolume? Volume) CheckRunRoot(
        string? configuredRoot,
        List<AgentSetupProblem> problems)
    {
        const string unusableRootVolumeLabel = "not checked (run root not usable)";
        if (string.IsNullOrWhiteSpace(configuredRoot))
        {
            problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootNotSet, "MTG_DATA_DIR is not set."));
            return ("not set", "not checked (no run root)", null);
        }

        var normalizedRoot = AgentRunRootRules.Normalize(configuredRoot);
        if (normalizedRoot is null)
        {
            problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInvalid, "MTG_DATA_DIR is not a usable Windows folder path."));
            return (configuredRoot, unusableRootVolumeLabel, null);
        }

        if (AgentRunRootRules.HasGitAncestor(normalizedRoot))
        {
            problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInsideGitWorktree, "The MTG_DATA_DIR folder is inside a Git worktree."));
        }

        try
        {
            if (_hasReparsePointComponent(normalizedRoot))
            {
                problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootLinked,
                    "A folder in the MTG_DATA_DIR path is a link or junction."));
            }

            var attributes = _getRootAttributes(normalizedRoot);
            if (attributes is null)
            {
                problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInvalid, "The MTG_DATA_DIR path does not exist."));
            }
            else if ((attributes.Value & FileAttributes.Directory) == 0)
            {
                problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInvalid, "The MTG_DATA_DIR path is a file."));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.RunRootInvalid,
                "The run root could not be inspected."));
            return (normalizedRoot, unusableRootVolumeLabel, null);
        }

        var volume = probe.GetVolume(normalizedRoot);
        if (!AgentRunRootRules.IsAcceptedVolume(volume) || volume != AgentRunRootVolume.LocalFixedNtfs)
        {
            problems.Add(AgentSetupProblem.ForRunRoot(AgentSetupProblemKind.UnsupportedVolume, "The MTG_DATA_DIR path is not on a local NTFS drive."));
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
