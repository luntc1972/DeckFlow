using SourceIO = System.IO.File;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Guards the source boundaries for accessing agent run files.</summary>
public sealed class AgentWorkbenchPrivacyGuardTests
{
    private static readonly string[] FileContentTokens =
    [
        "File." + "Open", "File." + "Read", "File" + "Stream",
        ".Open" + "Read(", ".Open" + "Text(", "Stream" + "Reader"
    ];

    /// <summary>Checks that Studio and the Core run reader never name the API key sources.</summary>
    [Fact]
    public void StudioAndReaderSource_NeverReferenceApiKeyFileOrVariables()
    {
        var root = GetRepoRoot();
        var sources = SourceFiles(Path.Combine(root, "DeckFlow.Studio")).Append(ReaderPath(root));
        AssertSourceExcludes(sources, ["agent-api" + ".key", "DECKFLOW_AGENT_" + "API_KEY"]);
    }

    /// <summary>Checks that Studio agent surfaces leave file reads and enumeration to the Core reader.</summary>
    [Fact]
    public void StudioAgentSource_NeverOpensOrEnumeratesFiles()
    {
        // A key-name scan alone would miss direct reads of private run files. Keep every run-file read behind the reader.
        var studio = Path.Combine(GetRepoRoot(), "DeckFlow.Studio");
        var sources = new[] { "Services", "Shared", "Models" }
            .SelectMany(folder => SourceFiles(Path.Combine(studio, folder, "Agent")))
            .Concat(new DirectoryInfo(Path.Combine(studio, "Pages")).GetFiles("AgentWorkbench.*")
                .Select(file => file.FullName).Where(IsSource));
        AssertSourceExcludes(sources,
        [
            .. FileContentTokens,
            "Directory." + "Enumerate", "Directory." + "GetFiles", "Directory." + "GetDirectories",
            "Directory." + "GetFileSystemEntries", ".Enumerate" + "Files(", ".Enumerate" + "Directories(",
            ".Enumerate" + "FileSystemInfos("
        ]);
    }

    /// <summary>Checks that the Core reader delegates file-content access to the run store.</summary>
    [Fact]
    public void ReaderSource_ReadsFileContentOnlyThroughStoreHelpers()
    {
        // A key-name scan alone would miss direct reads of private run files. The store helpers confine paths to the run root.
        AssertSourceExcludes([ReaderPath(GetRepoRoot())], FileContentTokens);
    }

    private static void AssertSourceExcludes(IEnumerable<string> sources, string[] tokens)
    {
        foreach (var source in sources)
        {
            var contents = SourceIO.ReadAllText(source);
            foreach (var token in tokens)
            {
                Assert.False(contents.Contains(token, StringComparison.Ordinal), $"{source} contains forbidden token '{token}'.");
            }
        }
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (var source in new DirectoryInfo(directory).GetFiles().Select(file => file.FullName).Where(IsSource))
        {
            yield return source;
        }

        foreach (var child in new DirectoryInfo(directory).GetDirectories())
        {
            if (child.Name is "bin" or "obj")
            {
                continue;
            }

            foreach (var source in SourceFiles(child.FullName))
            {
                yield return source;
            }
        }
    }

    private static bool IsSource(string path) => Path.GetExtension(path) is ".cs" or ".razor";

    private static string ReaderPath(string root) => Path.Combine(root, "DeckFlow.Core", "Agent", "AgentRunStoreReader.cs");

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
