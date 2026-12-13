using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Studio.Tests;

public sealed class VideoExclusionRoutingGuardTests
{
    [Fact]
    public void StudioPages_RouteExclusionRemovalsThroughCoordinator()
    {
        var pages = Path.Combine(GetRepoRoot(), "DeckFlow.Studio", "Pages");
        var calls = new Regex(
            @"(?:(?<receiver>\b\w+)\s*\.\s*)?\b(?<method>RemoveSkipAsync|UnblockVideoAsync)\s*\(");
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(pages, "*.razor*", SearchOption.AllDirectories)
                     .Where(file => file.EndsWith(".razor", StringComparison.Ordinal)
                                 || file.EndsWith(".razor.cs", StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file);
            foreach (Match call in calls.Matches(source))
            {
                var method = call.Groups["method"];
                // Studio pages inject VideoExclusionCoordinator as ExclusionCoordinator.
                if (method.Value == "UnblockVideoAsync" && call.Groups["receiver"].Value == "ExclusionCoordinator")
                {
                    continue;
                }

                var line = source.AsSpan(0, method.Index).Count('\n') + 1;
                violations.Add($"{Path.GetRelativePath(pages, file)}:{line}: {method.Value}");
            }
        }

        Assert.True(violations.Count == 0,
            "Route Studio page exclusion removals through VideoExclusionCoordinator."
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    private static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, ".editorconfig"))
                && File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the current test base directory.");
    }
}
