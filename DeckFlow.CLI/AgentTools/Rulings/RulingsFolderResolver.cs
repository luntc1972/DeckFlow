using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.AgentTools.Rulings;

internal static class RulingsFolderResolver
{
    /// <summary>Environment variable for the local rulings folder.</summary>
    internal const string EnvironmentVariableName = "DECKFLOW_RULINGS_DIR";

    /// <summary>Resolves and validates the existing folder used for local rulings.</summary>
    public static string Resolve(string? rulingsDirOption, Func<string, string?> getEnv)
    {
        string? directory = string.IsNullOrWhiteSpace(rulingsDirOption)
            ? getEnv(EnvironmentVariableName)
            : rulingsDirOption;
        const string existingFolderMessage = $"Specify an existing rulings folder with --rulings-dir or {EnvironmentVariableName}.";
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new AgentToolInputException(existingFolderMessage);
        }

        // Why: A relative path depends on the caller's current directory, and an existence check would probe a network path before refusal.
        string? fullPath = AgentRunRootRules.Normalize(directory);
        if (fullPath is null)
        {
            throw new AgentToolInputException("The rulings folder must be a full path with no \"..\" part, and not a network path.");
        }

        if (!Directory.Exists(fullPath))
        {
            throw new AgentToolInputException(existingFolderMessage);
        }

        // Why: The Git check inspects the written path, so it cannot detect a checkout reached through a link.
        if (AgentRunRootRules.HasReparsePointComponent(fullPath))
        {
            throw new AgentToolInputException("The rulings folder path must not go through a link.");
        }

        if (AgentRunRootRules.HasGitAncestor(fullPath))
        {
            throw new AgentToolInputException("The rulings folder must be outside every Git checkout.");
        }

        return fullPath;
    }
}
