using System.Security;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Provides the folder and store failure rules shared by the run's rulings readers.</summary>
internal static class AgentRunDeckRulingsRules
{
    /// <summary>Returns the configured safe folder or the reason it is unavailable.</summary>
    internal static (string? Folder, AgentRunDeckRulingsProblem? Problem) ResolveFolder(
        Func<string, string?> getEnvironment, IAgentRunRootProbe rootProbe)
    {
        var path = getEnvironment(RulingsFolderResolver.EnvironmentVariableName);
        if (string.IsNullOrWhiteSpace(path))
        {
            return (null, AgentRunDeckRulingsProblem.NoFolder);
        }

        try
        {
            var folder = AgentRunRootRules.Normalize(path);
            // Why: Refuse unsafe volumes before probing any path component.
            if (folder is not null && AgentRunRootRules.IsAcceptedVolume(rootProbe.GetVolume(folder)) &&
                !AgentRunRootRules.HasReparsePointComponent(folder) && Directory.Exists(folder) &&
                !AgentRunRootRules.HasGitAncestor(folder))
            {
                return (folder, null);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or SecurityException)
        {
            // Why: An inaccessible path is unavailable just as a path that fails validation is.
        }

        return (null, AgentRunDeckRulingsProblem.FolderCannotBeUsed);
    }

    /// <summary>Checks whether a store failure should be reported as unavailable.</summary>
    internal static bool IsRulingsStoreFailure(Exception exception) =>
        exception is AgentToolInputException or IOException or UnauthorizedAccessException or SecurityException;
}
