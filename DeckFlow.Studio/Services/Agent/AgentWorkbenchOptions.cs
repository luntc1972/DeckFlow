namespace DeckFlow.Studio.Services.Agent;

/// <summary>Configures the Studio Agent Workbench.</summary>
internal sealed class AgentWorkbenchOptions
{
    /// <summary>The configuration section for the Workbench.</summary>
    public const string SectionName = "AgentWorkbench";

    /// <summary>
    /// Gets or sets the optional absolute path to an existing CLI file.
    /// Set AgentWorkbench__CliPath to supply the setting through the environment.
    /// </summary>
    public string? CliPath { get; set; }

    /// <summary>Gets or sets the key file path passed as text to CLI init. Studio never opens the file.</summary>
    public string? ApiKeyFile { get; set; }
}
