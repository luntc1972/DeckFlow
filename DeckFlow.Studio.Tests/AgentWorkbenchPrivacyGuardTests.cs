using System.Reflection;

namespace DeckFlow.Studio.Tests;

public sealed class AgentWorkbenchPrivacyGuardTests
{
    [Fact]
    public void StudioAgentSource_ExemptsOnlyTheDraftStoreAndScansTheRunService()
    {
        const BindingFlags members = BindingFlags.Static | BindingFlags.NonPublic;
        var guard = typeof(Services.Agent.AgentWorkbenchPrivacyGuardTests);
        var root = Assert.IsType<string>(guard.GetMethod("GetRepoRoot", members)!.Invoke(null, null));
        var studio = Path.Combine(root, "DeckFlow.Studio");
        var sources = new[] { "Services", "Shared", "Models" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(studio, folder, "Agent"), "*",
                SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(studio, "Pages"), "AgentWorkbench.*"))
            .Where(path => Path.GetExtension(path) is ".cs" or ".razor")
            .ToArray();
        var scanned = new HashSet<string>(StringComparer.Ordinal);

        string ReadSource(string path)
        {
            scanned.Add(path);
            return string.Empty;
        }

        guard.GetMethod("AssertStudioSourceExcludesFileAccess", members)!
            .Invoke(null, [sources, (Func<string, string>)ReadSource]);

        Assert.Equal("AgentRunDraftStorage.cs", Path.GetFileName(Assert.Single(sources.Except(scanned))));
        Assert.Contains(Path.Combine(studio, "Services", "Agent", "AgentRunService.cs"), scanned);
    }
}
