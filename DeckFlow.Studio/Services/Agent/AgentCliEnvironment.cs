namespace DeckFlow.Studio.Services.Agent;

/// <summary>Builds the environment Studio supplies to the CLI child process.</summary>
/// <remarks>
/// SystemRoot and windir are retained for Windows name resolution when the child environment is cleared.
/// TEMP and TMP carry folder paths without secrets. Without them, the published CLI can fail to extract
/// its bundle and the Debug CLI can fail to create System.CommandLine sentinel files under the Windows directory.
/// Parent API-key, session, and proxy variables stay out of the child environment (D-21).
/// Init can receive the explicitly configured API key file path (D-24).
/// </remarks>
internal static class AgentCliEnvironment
{
    private const string ApiKeyFileVariable = "DECKFLOW_AGENT_API_KEY_FILE";

    /// <summary>Gets the environment variable names allowed in the child process.</summary>
    public static IReadOnlyList<string> AllowedNames { get; } =
        Array.AsReadOnly(new[] { IAgentHostEnvironment.RunRootVariable, "SystemRoot", "TEMP", "TMP", "windir" });

    /// <summary>Sets the run root and copies the non-empty allow-listed Windows settings.</summary>
    /// <param name="runRoot">The run root supplied to the CLI.</param>
    /// <param name="host">The Studio host environment.</param>
    /// <param name="apiKeyFile">The configured key file path for init, if any.</param>
    /// <returns>The environment variables in ordinal-ignore-case order.</returns>
    /// <exception cref="ArgumentException">The run root is empty or whitespace.</exception>
    public static IReadOnlyDictionary<string, string> Build(
        string runRoot, IAgentHostEnvironment host, string? apiKeyFile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runRoot);

        var environment = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in AllowedNames)
        {
            var value = name == IAgentHostEnvironment.RunRootVariable ? runRoot : host.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(value))
            {
                environment.Add(name, value);
            }
        }

        if (!string.IsNullOrWhiteSpace(apiKeyFile))
        {
            environment.Add(ApiKeyFileVariable, apiKeyFile);
        }

        return environment;
    }
}
