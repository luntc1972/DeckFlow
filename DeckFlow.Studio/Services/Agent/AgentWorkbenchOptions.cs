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

    /// <summary>Gets or sets the private folder path as text. Studio never opens the folder.</summary>
    public string? AgentPrivateDir { get; set; }

    /// <summary>Gets or sets the DeckFlow checkout path as text. Studio never opens the checkout.</summary>
    public string? CheckoutPath { get; set; }
}
