namespace DeckFlow.Studio.Services.Agent;

/// <summary>Lets tests supply the run root and platform independently of the host process.</summary>
internal interface IAgentHostEnvironment
{
    /// <summary>The environment variable that configures the run root.</summary>
    const string RunRootVariable = "MTG_DATA_DIR";

    /// <summary>Gets the value of the named environment variable.</summary>
    string? GetEnvironmentVariable(string name);

    /// <summary>Gets whether the host is running on Windows.</summary>
    bool IsWindows { get; }

    /// <summary>Gets the directory of the host executable, when known.</summary>
    string? ProcessDirectory { get; }
}
