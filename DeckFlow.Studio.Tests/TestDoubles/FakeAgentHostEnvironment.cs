using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.Tests;

/// <summary>Supplies host settings without changing the process environment.</summary>
internal sealed class FakeAgentHostEnvironment : IAgentHostEnvironment
{
    /// <summary>Gets the environment variables to expose to the services under test.</summary>
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public string? GetEnvironmentVariable(string name) => Variables.GetValueOrDefault(name);

    /// <inheritdoc />
    public bool IsWindows { get; set; } = true;

    /// <inheritdoc />
    public string? ProcessDirectory { get; set; }
}
