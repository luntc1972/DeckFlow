using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks the shared path, volume, and component rules for run roots.</summary>
public sealed class AgentRunRootRulesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    /// <summary>Finds a Git directory at the supplied path.</summary>
    [Fact]
    public void HasGitAncestor_GitDirectoryAtLeaf_ReturnsTrue()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));

        Assert.True(AgentRunRootRules.HasGitAncestor(_root));
    }

    /// <summary>Finds a Git worktree marker two levels above the supplied path.</summary>
    [Fact]
    public void HasGitAncestor_GitFileTwoLevelsUp_ReturnsTrue()
    {
        File.WriteAllText(Path.Combine(_root, ".git"), "gitdir: ../repository/.git/worktrees/sample");
        var leaf = Directory.CreateDirectory(Path.Combine(_root, "parent", "leaf"));

        Assert.True(AgentRunRootRules.HasGitAncestor(leaf.FullName));
    }

    /// <summary>Returns false when the path has no Git marker in its ancestry.</summary>
    [Fact]
    public void HasGitAncestor_NoGitMarker_ReturnsFalse()
    {
        Assert.False(AgentRunRootRules.HasGitAncestor(_root));
    }

    /// <summary>Finds a Git marker even when the supplied leaf does not exist.</summary>
    [Fact]
    public void HasGitAncestor_MissingLeafUnderGitTree_ReturnsTrue()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));

        Assert.True(AgentRunRootRules.HasGitAncestor(Path.Combine(_root, "missing")));
    }

    /// <summary>Rejects missing, blank, and relative paths.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("relative/root")]
    public void Normalize_MissingBlankOrRelativePath_ReturnsNull(string? path)
    {
        Assert.Null(AgentRunRootRules.Normalize(path));
    }

    /// <summary>Rejects paths with two leading separators on the current platform.</summary>
    [Fact]
    public void Normalize_UncPath_ReturnsNull()
    {
        var path = OperatingSystem.IsWindows() ? @"\\server\share" : "//server/share";

        Assert.Null(AgentRunRootRules.Normalize(path));
    }

    /// <summary>Rejects a leading separator followed by a question mark, including the <c>\??\</c> device prefix.</summary>
    [Theory]
    [InlineData(@"\??\UNC\server\share\runs")]
    [InlineData(@"\??\C:\runs")]
    [InlineData("/??/UNC/server/share/runs")]
    [InlineData(@"\?x\y")]
    [InlineData("/?")]
    public void Normalize_SeparatorThenQuestionMark_ReturnsNull(string path)
    {
        Assert.Null(AgentRunRootRules.Normalize(path));
    }

    /// <summary>Rejects parent traversal in a fully qualified path.</summary>
    [Fact]
    public void Normalize_ParentSegment_ReturnsNull()
    {
        Assert.Null(AgentRunRootRules.Normalize(Path.Combine(_root, "folder", "..", "leaf")));
    }

    /// <summary>Resolves a fully qualified path using the platform path rules.</summary>
    [Fact]
    public void Normalize_FullyQualifiedPath_ReturnsFullPath()
    {
        var path = Path.Combine(_root, ".", "leaf");

        Assert.Equal(Path.GetFullPath(path), AgentRunRootRules.Normalize(path));
    }

    /// <summary>Accepts exactly the volumes supported by the run store.</summary>
    [Theory]
    [InlineData(AgentRunRootVolume.Unknown, false)]
    [InlineData(AgentRunRootVolume.LocalFixedNtfs, true)]
    [InlineData(AgentRunRootVolume.NonNtfs, false)]
    [InlineData(AgentRunRootVolume.Network, false)]
    [InlineData(AgentRunRootVolume.LocalLinux, true)]
    public void IsAcceptedVolume_EachVolume_AcceptsOnlyLocalFixedNtfsAndLocalLinux(AgentRunRootVolume volume, bool accepted)
    {
        Assert.Equal(accepted, AgentRunRootRules.IsAcceptedVolume(volume));
    }

    /// <summary>Accepts an ordinary directory with no reparse-point components.</summary>
    [Fact]
    public void HasReparsePointComponent_PlainDirectory_ReturnsFalse()
    {
        Assert.False(AgentRunRootRules.HasReparsePointComponent(_root));
    }

    /// <summary>Accepts missing components without creating them.</summary>
    [Fact]
    public void HasReparsePointComponent_MissingLeaf_ReturnsFalseAndCreatesNothing()
    {
        var leaf = Path.Combine(_root, "missing-parent", "missing-leaf");

        Assert.False(AgentRunRootRules.HasReparsePointComponent(leaf));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    /// <summary>Rejects a directory symlink anywhere in the root path.</summary>
    [Fact]
    public void HasReparsePointComponent_DirectorySymlinkComponent_ReturnsTrue()
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "target"));
        var link = Path.Combine(_root, "link");
        try
        {
            Directory.CreateSymbolicLink(link, target.FullName);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip("This operating system cannot create directory symbolic links for the run root test.");
        }

        Assert.True(AgentRunRootRules.HasReparsePointComponent(Path.Combine(link, "leaf")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(target.FullName));
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
