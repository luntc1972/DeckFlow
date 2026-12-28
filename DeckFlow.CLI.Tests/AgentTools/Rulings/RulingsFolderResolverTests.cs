using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.Tests.AgentTools.Rulings;

public sealed class RulingsFolderResolverTests : IDisposable
{
    private readonly RulingsTestFolder _folder = new();

    /// <summary>Checks precedence, the environment fallback, and the missing-folder refusal.</summary>
    [Fact]
    public void Resolve_OptionEnvironmentOrMissingFolder_UsesPrecedenceAndRequiresExistingFolder()
    {
        var option = Directory.CreateDirectory(Path.Combine(_folder.Path, "option"));
        var environment = Directory.CreateDirectory(Path.Combine(_folder.Path, "environment"));
        var missing = Path.Combine(_folder.Path, "missing");

        string? GetEnv(string name) => name == "DECKFLOW_RULINGS_DIR" ? environment.FullName : null;

        Assert.Equal(option.FullName, RulingsFolderResolver.Resolve(Path.Combine(option.FullName, "."), GetEnv));
        Assert.Equal(environment.FullName, RulingsFolderResolver.Resolve(null, GetEnv));

        const string expected = "Specify an existing rulings folder with --rulings-dir or DECKFLOW_RULINGS_DIR.";
        Assert.Equal(expected, Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(null, _ => null)).Message);
        Assert.Equal(expected, Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(missing, GetEnv)).Message);
        Assert.Equal(expected, Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(null, _ => missing)).Message);
        Assert.False(Directory.Exists(missing));
    }

    /// <summary>Checks path shape before other checks for either configuration source.</summary>
    [Theory]
    [InlineData("rulings-relative-does-not-exist")]
    [InlineData(".")]
    [InlineData(@"\\server\share\rulings")]
    [InlineData("//server/share/rulings")]
    public void Resolve_RelativeOrNetworkPath_RefusesBeforeOtherChecks(string path)
    {
        AssertPathShapeRefused(path);
    }

    /// <summary>Checks refusal of a parent segment in a path to an existing folder.</summary>
    [Fact]
    public void Resolve_ParentSegmentPath_RefusesBeforeOtherChecks()
    {
        var existing = Directory.CreateDirectory(Path.Combine(_folder.Path, "existing"));
        var path = Path.Combine(existing.FullName, "..", existing.Name);
        AssertPathShapeRefused(path);
    }

    private static void AssertPathShapeRefused(string path)
    {
        const string expected = "The rulings folder must be a full path with no \"..\" part, and not a network path.";
        Assert.Equal(expected, Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(path, _ => null)).Message);
        Assert.Equal(expected, Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(null, _ => path)).Message);
    }

    /// <summary>Checks refusal inside a checkout or worktree for either configuration source.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Resolve_GitAncestor_RefusesWithoutCreatingFiles(bool gitMarkerIsFile, bool useEnvironment)
    {
        string marker = Path.Combine(_folder.Path, ".git");
        if (gitMarkerIsFile)
        {
            File.WriteAllText(marker, "gitdir: worktree-marker");
        }
        else
        {
            Directory.CreateDirectory(marker);
        }

        string target = Directory.CreateDirectory(Path.Combine(_folder.Path, "parent", "rulings")).FullName;
        var error = Assert.Throws<AgentToolInputException>(() =>
            RulingsFolderResolver.Resolve(useEnvironment ? null : target, _ => useEnvironment ? target : null));

        Assert.Equal("The rulings folder must be outside every Git checkout.", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    /// <summary>Checks that links into a checkout fail the link check before the Git check.</summary>
    [Fact]
    public void Resolve_LinkIntoGitCheckout_RefusesWithoutCreatingFiles()
    {
        string checkout = Directory.CreateDirectory(Path.Combine(_folder.Path, "checkout")).FullName;
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        string target = Directory.CreateDirectory(Path.Combine(checkout, "rulings")).FullName;
        string link = Path.Combine(_folder.Path, "link");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip("This operating system cannot create directory symbolic links for the rulings folder test.");
        }

        var error = Assert.Throws<AgentToolInputException>(() => RulingsFolderResolver.Resolve(link, _ => null));

        Assert.Equal("The rulings folder path must not go through a link.", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    /// <inheritdoc/>
    public void Dispose() => _folder.Dispose();
}
