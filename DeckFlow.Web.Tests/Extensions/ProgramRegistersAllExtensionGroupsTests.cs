using System.Text.RegularExpressions;
using Xunit;

namespace DeckFlow.Web.Tests.Extensions;

/// <summary>
/// Source-reading tripwire for the composition root. An <c>AddDeckFlow*</c> extension group can be
/// written, reviewed and merged without ever being called from <c>Program.cs</c>, and nothing fails:
/// the services it would have registered are simply absent until something resolves one. This guard
/// requires reachability for groups declared in Web and in the two explicitly listed Core files.
/// </summary>
/// <remarks>
/// Reads source text rather than booting the app, matching the <c>CarveOutGuardTests</c> house style.
/// A <c>WebApplicationFactory</c> approach would need <c>Microsoft.AspNetCore.Mvc.Testing</c>, a new
/// dependency this guard does not justify. Follows calls inside reachable registration groups
/// transitively, including groups and helpers in Hosting. Hosting sources are used only for traversal.
/// </remarks>
public sealed class ProgramRegistersAllExtensionGroupsTests
{
    [Fact]
    public void Program_CallsEveryDeclaredAddDeckFlowExtension()
    {
        var repoRoot = GetRepoRoot();
        var webProject = Path.Combine(repoRoot, "DeckFlow.Web");
        var programPath = Path.Combine(webProject, "Program.cs");

        // Why: the importer and resilience registration groups now live in Core; list exactly these two
        // files so the Web scan stays whole-project and no other Core group joins the guard.
        var movedCoreSources = new[]
        {
            Path.Combine(repoRoot, "DeckFlow.Core", "Loading", "DeckImporterServiceCollectionExtensions.cs"),
            Path.Combine(repoRoot, "DeckFlow.Core", "Integration", "ResiliencePipelineFactory.cs"),
        };

        // Why: Web can reach required registrations through Hosting, which also contains CLI-only groups.
        var hostingProject = Path.Combine(repoRoot, "DeckFlow.Hosting");
        var groups = EnumerateProjectSources(webProject)
            .Concat(movedCoreSources)
            .Where(path => !string.Equals(path, programPath, StringComparison.OrdinalIgnoreCase))
            .Select(path => (Path: path, RequiresReachability: true))
            .Concat(EnumerateProjectSources(hostingProject).Select(path => (Path: path, RequiresReachability: false)))
            .SelectMany(projectSource =>
            {
                var source = StripComments(File.ReadAllText(projectSource.Path));
                var publicGroups = Regex.Matches(source, @"public static IServiceCollection\s+(AddDeckFlow\w+)\s*\([^)]*\)");
                // Why: private composition helpers can reach public groups but are not themselves required groups.
                var helpers = Regex.Matches(source, @"private static IServiceCollection\s+(\w+)\s*\([^)]*\)");
                return publicGroups.Concat(helpers)
                    .Select(match => new
                    {
                        Name = match.Groups[1].Value,
                        Body = ReadBody(source, match.Index + match.Length),
                        IsRequiredGroup = projectSource.RequiresReachability && match.Value.StartsWith("public ", StringComparison.Ordinal)
                    });
            })
            .ToLookup(group => group.Name, StringComparer.Ordinal);
        var declared = groups.Where(group => group.Any(method => method.IsRequiredGroup))
            .Select(group => group.Key).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        var methodNames = groups.Select(group => group.Key).ToArray();
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue(StripComments(File.ReadAllText(programPath)));

        // Why: registration groups can compose other groups; follow only bodies reached from
        // Program.cs so an orphan group (including an orphan cycle) cannot satisfy the guard.
        while (pending.TryDequeue(out var body))
        {
            foreach (var name in methodNames)
            {
                if (Regex.IsMatch(body, @"\b" + Regex.Escape(name) + @"\s*\(") && reachable.Add(name))
                {
                    foreach (var groupBody in groups[name])
                    {
                        pending.Enqueue(groupBody.Body);
                    }
                }
            }
        }

        var uncalled = declared.Where(name => !reachable.Contains(name)).ToArray();

        Assert.NotEmpty(declared);
        Assert.True(
            uncalled.Length == 0,
            $"Declared but unreachable from Program.cs: {string.Join(", ", uncalled)}");
    }

    private static string ReadBody(string source, int start)
    {
        while (char.IsWhiteSpace(source[start]))
        {
            start++;
        }

        if (source.AsSpan(start).StartsWith("=>", StringComparison.Ordinal))
        {
            return source[start..source.IndexOf(';', start)];
        }

        Assert.Equal('{', source[start]);
        var depth = 1;
        var end = start + 1;
        while (end < source.Length && depth > 0)
        {
            if (source[end] == '{')
            {
                depth++;
            }
            else if (source[end] == '}')
            {
                depth--;
            }

            end++;
        }

        Assert.Equal(0, depth);
        return source[(start + 1)..(end - 1)];
    }

    // Why: a commented-out call still contains the method name, so a raw Contains check passes on
    // source that no longer registers anything -- proved by mutation. Block comments go first, then
    // whole-line // comments. Trailing // comments are left alone so a URL literal earlier on a real
    // registration line cannot swallow the call that follows it.
    private static string StripComments(string source)
    {
        var withoutBlocks = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        return string.Join(
            '\n',
            withoutBlocks
                .Split('\n')
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    private static IEnumerable<string> EnumerateProjectSources(string projectDirectory)
        => Directory
            .EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string GetRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DeckFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the current test base directory.");
    }
}
