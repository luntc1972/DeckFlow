namespace DeckFlow.CLI.AgentTools;

internal static class AgentDataDirResolver
{
    public static string Resolve(string? dataDirOption, Func<string, string?> getEnv)
    {
        var directory = string.IsNullOrWhiteSpace(dataDirOption) ? getEnv("MTG_DATA_DIR") : dataDirOption;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            throw new AgentToolInputException("Specify an existing data directory with --data-dir or MTG_DATA_DIR.");
        }

        return Path.GetFullPath(directory);
    }
}
