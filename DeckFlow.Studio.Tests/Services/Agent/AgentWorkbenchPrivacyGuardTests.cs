using System.Text.RegularExpressions;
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

    /// <summary>Allows one reference to the key file variable in the CLI environment builder.</summary>
    [Fact]
    public void StudioAndReaderSource_NeverReferenceApiKeyFileOrVariables()
    {
        var root = GetRepoRoot();
        var studio = Path.Combine(root, "DeckFlow.Studio");
        var allowedSource = Path.Combine(studio, "Services", "Agent", "AgentCliEnvironment.cs");
        const string valueVariable = "DECKFLOW_AGENT_" + "API_KEY";
        const string fileVariable = valueVariable + "_FILE";
        string[] forbidden = ["agent-api" + ".key", valueVariable];

        var contents = SourceIO.ReadAllText(allowedSource);
        var index = contents.IndexOf(fileVariable, StringComparison.Ordinal);
        Assert.True(index >= 0, $"{allowedSource} must contain '{fileVariable}'.");
        Assert.Equal(index, contents.LastIndexOf(fileVariable, StringComparison.Ordinal));
        var sanitized = contents.Remove(index, fileVariable.Length);
        Assert.All(forbidden, token =>
            Assert.False(sanitized.Contains(token, StringComparison.Ordinal), $"{allowedSource} contains forbidden token '{token}'."));

        var sources = SourceFiles(studio).Append(ReaderPath(root));
        AssertSourceExcludes(sources.Where(source => !string.Equals(source, allowedSource, StringComparison.Ordinal)), forbidden, SourceIO.ReadAllText);
    }

    /// <summary>Checks that Studio sources which name the key file setting cannot access files or directories.</summary>
    [Fact]
    public void StudioSource_NamesApiKeyFile_DoesNotUseFileApis()
    {
        var studio = Path.Combine(GetRepoRoot(), "DeckFlow.Studio");
        foreach (var source in SourceFiles(studio))
        {
            var contents = SourceIO.ReadAllText(source);
            if (contents.Contains("ApiKeyFile", StringComparison.OrdinalIgnoreCase))
            {
                var access = Regex.Match(contents, @"\b(?:File|Directory|FileInfo|DirectoryInfo|FileStream|StreamReader|Path\s*\.\s*Exists)\b");
                Assert.False(access.Success, $"{source} names the key file option and uses '{access.Value}'.");
            }
        }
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
        AssertStudioSourceExcludesFileAccess(sources, SourceIO.ReadAllText);
    }

    /// <summary>Checks that another filename remains guarded for every token allowed in the draft store.</summary>
    [Fact]
    public void StudioAgentSource_DraftStoreExemptionDoesNotApplyToOtherFiles()
    {
        const string draftStore = "AgentRunDraftStorage.cs";
        const string otherSource = "OtherAgentRunDraftStorage.cs";
        foreach (var token in StudioFileAccessTokens)
        {
            AssertStudioSourceExcludesFileAccess([draftStore], _ => token);
            var failure = Assert.Throws<Xunit.Sdk.FalseException>(() =>
                AssertStudioSourceExcludesFileAccess([draftStore, otherSource], _ => token));
            Assert.Contains($"{otherSource} contains forbidden token '{token}'.", failure.Message);
        }
    }

    private static readonly string[] StudioFileAccessTokens =
    [
        .. FileContentTokens,
        "Directory." + "Enumerate", "Directory." + "GetFiles", "Directory." + "GetDirectories",
        "Directory." + "GetFileSystemEntries", ".Enumerate" + "Files(", ".Enumerate" + "Directories(",
        ".Enumerate" + "FileSystemInfos("
    ];

    private static void AssertStudioSourceExcludesFileAccess(IEnumerable<string> sources, Func<string, string> readSource)
    {
        // Why: The owner decided on 2026-12-25 that wizard drafts are saved to disk.
        AssertSourceExcludes(
            sources.Where(source => !string.Equals(Path.GetFileName(source), "AgentRunDraftStorage.cs", StringComparison.Ordinal)),
            StudioFileAccessTokens,
            readSource);
    }

    /// <summary>Checks that the Core reader delegates file-content access to the run store.</summary>
    [Fact]
    public void ReaderSource_ReadsFileContentOnlyThroughStoreHelpers()
    {
        // A key-name scan alone would miss direct reads of private run files. The store helpers confine paths to the run root.
        AssertSourceExcludes([ReaderPath(GetRepoRoot())], FileContentTokens, SourceIO.ReadAllText);
    }

    private static void AssertSourceExcludes(IEnumerable<string> sources, string[] tokens, Func<string, string> readSource)
    {
        foreach (var source in sources)
        {
            var contents = readSource(source);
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
