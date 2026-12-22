using Microsoft.Extensions.Options;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Locates the CLI executable using the current Workbench settings.</summary>
/// <param name="options">The monitored Workbench options.</param>
/// <param name="host">The Studio host environment.</param>
internal sealed class AgentCliLocator(IOptionsMonitor<AgentWorkbenchOptions> options, IAgentHostEnvironment host)
{
    /// <summary>The name of the CLI executable shipped alongside Studio.</summary>
    public const string DefaultFileName = "DeckFlow.CLI.exe";

    /// <summary>Returns the selected CLI path and its usability.</summary>
    public AgentCliLocation Locate()
    {
        var overridePath = options.CurrentValue.CliPath;
        if (overridePath is not null)
        {
            string? problem = null;
            if (!Path.IsPathFullyQualified(overridePath))
            {
                problem = "The CLI path setting must be an absolute path to DeckFlow.CLI.exe.";
            }
            else if (!File.Exists(overridePath))
            {
                problem = "No file exists at the CLI path setting.";
            }

            return new AgentCliLocation
            {
                Path = overridePath,
                Source = AgentCliPathSource.Override,
                IsUsable = problem is null,
                Problem = problem
            };
        }

        var processDirectory = host.ProcessDirectory;
        if (string.IsNullOrEmpty(processDirectory))
        {
            return new AgentCliLocation
            {
                Path = string.Empty,
                Source = AgentCliPathSource.Default,
                IsUsable = false,
                Problem = "Studio could not determine its own folder."
            };
        }

        var defaultPath = Path.Combine(processDirectory, DefaultFileName);
        var exists = File.Exists(defaultPath);
        return new AgentCliLocation
        {
            Path = defaultPath,
            Source = AgentCliPathSource.Default,
            IsUsable = exists,
            Problem = exists ? null : "DeckFlow.CLI.exe was not found next to DeckFlow.Studio.exe."
        };
    }
}
