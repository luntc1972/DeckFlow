namespace DeckFlow.Studio.Services.Agent;

/// <summary>Reads the run root and platform information from the host process.</summary>
internal sealed class SystemAgentHostEnvironment : IAgentHostEnvironment
{
    /// <inheritdoc />
    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    /// <inheritdoc />
    public bool IsWindows => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public string? ProcessDirectory => Path.GetDirectoryName(Environment.ProcessPath);
}
