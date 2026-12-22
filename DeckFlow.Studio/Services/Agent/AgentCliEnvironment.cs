namespace DeckFlow.Studio.Services.Agent;

/// <summary>Builds the environment Studio supplies to the CLI child process.</summary>
/// <remarks>
/// SystemRoot and windir are retained for Windows name resolution when the child environment
/// is cleared. Lead spike S5 will verify this on the target host.
/// Proxy settings are excluded by owner decision D-21.
/// </remarks>
internal static class AgentCliEnvironment
{
    /// <summary>Gets the environment variable names allowed in the child process.</summary>
    public static IReadOnlyList<string> AllowedNames { get; } =
        Array.AsReadOnly(new[] { IAgentHostEnvironment.RunRootVariable, "SystemRoot", "windir" });

    /// <summary>Sets the run root and copies the non-empty allow-listed Windows settings.</summary>
    /// <param name="runRoot">The run root supplied to the CLI.</param>
    /// <param name="host">The Studio host environment.</param>
    /// <returns>The environment variables in ordinal-ignore-case order.</returns>
    /// <exception cref="ArgumentException">The run root is empty or whitespace.</exception>
    public static IReadOnlyDictionary<string, string> Build(string runRoot, IAgentHostEnvironment host)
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

        return environment;
    }
}
