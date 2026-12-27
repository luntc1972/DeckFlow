using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio;

internal static class StudioDataDirectory
{
    internal static string Resolve()
    {
        var dataDir = Environment.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable);
        var root = string.IsNullOrWhiteSpace(dataDir)
            ? Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "studio")
            : Path.Combine(dataDir, "studio");
        return Path.GetFullPath(root);
    }
}
