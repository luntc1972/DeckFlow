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
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            throw new AgentToolInputException($"Specify an existing rulings folder with --rulings-dir or {EnvironmentVariableName}.");
        }

        string fullPath = Path.GetFullPath(directory);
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
