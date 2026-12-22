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
}
