using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Covers the answers returned by the run's saved rulings reader.</summary>
public sealed class AgentRunDeckRulingsTests
{
    private const string DeckName = "fixture-deck";
    private const string SnapshotName = "cutlab-rulings.json";
    private const string NoFolder = "Saved card rulings were not used: no rulings folder is set.";
    private const string UnusableFolder = "Saved card rulings were not used: the rulings folder cannot be used.";
    private const string UnreadableFile = "Saved card rulings were not used: the rulings file could not be read.";
    private static readonly TimeProvider Clock = new FixedTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    /// <summary>Checks that unnamed runs never ask for a rulings folder.</summary>
    [Fact]
    public void Read_NoDeckName_ReturnsNotNamedWithoutReadingEnvironment()
    {
        var reader = new AgentRunDeckRulings(null,
            _ => throw new InvalidOperationException("The environment reader must not run."),
            new VolumeProbe(_ => throw new InvalidOperationException("The volume probe must not run.")),
            _ => throw new InvalidOperationException("The store factory must not run."));

        var result = reader.Read();

        Assert.True(result.IsNotNamed);
        Assert.Null(result.Rulings);
        Assert.Null(result.Problem);
        Assert.Null(result.Message);
    }

    /// <summary>Checks that an absent or blank setting reports no folder.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    public void Read_FolderSettingUnsetOrBlank_ReturnsNoFolder(string? folder)
    {
        AssertUnavailable(CreateReader(folder).Read(), AgentRunDeckRulingsProblem.NoFolder, NoFolder);
    }

    /// <summary>Checks that the configured folder must already exist.</summary>
    [Fact]
    public void Read_MissingFolder_ReturnsFolderCannotBeUsed()
    {
        using var temp = new RulingsTestFolder();

        var result = CreateReader(Path.Combine(temp.Path, "missing")).Read();

        AssertUnavailable(result, AgentRunDeckRulingsProblem.FolderCannotBeUsed, UnusableFolder);
    }

    /// <summary>Checks that a Git checkout cannot contain the configured folder.</summary>
    [Fact]
    public void Read_FolderInsideGitCheckout_ReturnsFolderCannotBeUsed()
    {
        using var temp = new RulingsTestFolder();
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git"));
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, "rulings")).FullName;

        var result = CreateReader(folder).Read();

        AssertUnavailable(result, AgentRunDeckRulingsProblem.FolderCannotBeUsed, UnusableFolder);
    }

    /// <summary>Checks that volume rejection takes precedence over a reparse point in the path.</summary>
    [Fact]
    public void Read_RejectedVolume_RefusesBeforeProbingPathComponents()
    {
        using var temp = new RulingsTestFolder();
        var target = Directory.CreateDirectory(Path.Combine(temp.Path, "target")).FullName;
        var link = Path.Combine(temp.Path, "rulings-link");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"Cannot create a directory symbolic link for the rulings folder test: {exception.Message}");
        }

        // Why: Checking the link first would reject the path before the volume probe could record it.
        var probedPaths = new List<string>();
        var probe = new VolumeProbe(path =>
        {
            probedPaths.Add(path);
            return AgentRunRootVolume.Network;
        });

        var result = CreateReader(link, probe).Read();

        Assert.Equal(link, Assert.Single(probedPaths));
        AssertUnavailable(result, AgentRunDeckRulingsProblem.FolderCannotBeUsed, UnusableFolder);
    }

    /// <summary>Checks that a missing snapshot is a successful empty read.</summary>
    [Fact]
    public void Read_MissingSnapshot_ReturnsEmptyRulings()
    {
        using var temp = new RulingsTestFolder();

        var result = CreateReader(temp.Path).Read();

        Assert.Empty(AssertRead(result));
    }

    /// <summary>Checks that only the named deck's rulings are returned, in saved order.</summary>
    [Fact]
    public void Read_SnapshotWithMultipleDecks_ReturnsOnlyNamedDeckRulingsInSavedOrder()
    {
        using var temp = new RulingsTestFolder();
        var store = new RulingsStore(temp.Path, Clock);
        store.Save(CreateRuling("Zulu"), saveToWaitingList: false, DeckName, nameChecked: true, savedBy: RulingSavedBy.Owner);
        store.Save(CreateRuling("Other card"), saveToWaitingList: false, "other-deck", nameChecked: true, savedBy: RulingSavedBy.Owner);
        store.Save(CreateRuling("Waiting card"), saveToWaitingList: true, deckName: null, nameChecked: true, savedBy: RulingSavedBy.Owner);
        store.Save(CreateRuling("Alpha"), saveToWaitingList: false, DeckName, nameChecked: true, savedBy: RulingSavedBy.Owner);

        var result = CreateReader(temp.Path).Read();

        Assert.Equal(new[] { "Zulu", "Alpha" }, AssertRead(result).Select(ruling => ruling.Name));
    }

    /// <summary>Checks that invalid JSON produces a fixed message without file details.</summary>
    [Fact]
    public void Read_InvalidJson_ReturnsFileCouldNotBeReadWithoutPath()
    {
        using var temp = new RulingsTestFolder();
        var snapshotPath = Path.Combine(temp.Path, SnapshotName);
        File.WriteAllText(snapshotPath, "{invalid JSON");

        var result = CreateReader(temp.Path).Read();

        AssertUnavailable(result, AgentRunDeckRulingsProblem.FileCouldNotBeRead, UnreadableFile);
        Assert.DoesNotContain(snapshotPath, result.Message!, StringComparison.Ordinal);
    }

    /// <summary>Checks that a missing snapshot with an active writer times out as unavailable.</summary>
    [Fact]
    public void Read_MissingSnapshotWithHeldWriterLock_ReturnsFileCouldNotBeRead()
    {
        using var temp = new RulingsTestFolder();
        using var writerLock = File.Open(Path.Combine(temp.Path, "cutlab-rulings.lock"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

        var result = CreateReader(temp.Path,
            createStore: folder => new RulingsStore(folder, Clock, lockWait: TimeSpan.Zero)).Read();

        AssertUnavailable(result, AgentRunDeckRulingsProblem.FileCouldNotBeRead, UnreadableFile);
    }

    private static AgentRunDeckRulings CreateReader(string? configuredFolder, IAgentRunRootProbe? probe = null,
        Func<string, RulingsStore>? createStore = null) =>
        new(DeckName, variable =>
        {
            Assert.Equal(RulingsFolderResolver.EnvironmentVariableName, variable);
            return configuredFolder;
        }, probe ?? new VolumeProbe(_ => AgentRunRootVolume.LocalFixedNtfs),
            createStore ?? (folder => new RulingsStore(folder, Clock)));

    private static RulingException CreateRuling(string name) => new()
    {
        Name = name,
        Add = ["ramp"],
        Remove = [],
        Reason = "Counts as ramp."
    };

    private static IReadOnlyList<DeckRuling> AssertRead(AgentRunDeckRulingsResult result)
    {
        Assert.False(result.IsNotNamed);
        Assert.Null(result.Problem);
        Assert.Null(result.Message);
        return Assert.IsAssignableFrom<IReadOnlyList<DeckRuling>>(result.Rulings);
    }

    private static void AssertUnavailable(AgentRunDeckRulingsResult result, AgentRunDeckRulingsProblem problem,
        string message)
    {
        Assert.False(result.IsNotNamed);
        Assert.Null(result.Rulings);
        Assert.Equal(problem, result.Problem);
        Assert.Equal(message, result.Message);
    }

    private sealed class VolumeProbe(Func<string, AgentRunRootVolume> getVolume) : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => getVolume(fullPath);
    }
}
