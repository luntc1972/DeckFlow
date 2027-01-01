using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string UnusableRulingsFolder = "Card rulings are not available for this run: the rulings folder cannot be used.";
    private const string UnreadableRulingsFile = "Card rulings are not available for this run: the rulings file could not be read.";
    private const string UnwritableRulingsFile = "The ruling was not saved: the rulings file could not be written.";
    private const string PrivateRulingDeck = "private-ruling-deck-marker";
    private const string PrivateRulingReason = "Private ruling reason marker.";

    /// <summary>Refuses a probe-reported network volume even when a rulings folder already exists.</summary>
    [Fact]
    public async Task Ruling_NetworkVolume_RefusesListAndSaveWithoutChangingFolder()
    {
        using var run = new RulingFixture { VolumeProbe = new RulingVolumeProbe(_ => AgentRunRootVolume.Network) };
        await run.InitAsync();

        await AssertRulingFolderRefusedAsync(run);
    }

    /// <summary>Refuses a link to a valid rulings folder without changing its target.</summary>
    [Fact]
    public async Task Ruling_LinkToFolder_RefusesListAndSaveWithoutChangingTarget()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var link = Path.Combine(run.Root, "rulings-link");
        try
        {
            Directory.CreateSymbolicLink(link, run.Folder);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"Cannot create a directory symbolic link for the rulings folder test: {exception.Message}");
        }

        run.ConfiguredFolder = link;
        var probedPaths = RecordRulingVolumeProbes(run, AgentRunRootVolume.LocalFixedNtfs);
        await AssertRulingFolderRefusedAsync(run);
        Assert.Equal(new[] { link, link }, probedPaths);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    /// <summary>Refuses unsafe path forms before invoking the volume probe.</summary>
    [Theory]
    [InlineData("relative/rulings")]
    [InlineData(@"\\server\share\rulings")]
    [InlineData(@"\??\C:\rulings")]
    [InlineData(null)]
    public async Task Ruling_UnsafePathForm_RefusesListAndSaveBeforeVolumeProbe(string? path)
    {
        using var run = new RulingFixture
        {
            VolumeProbe = new RulingVolumeProbe(_ => throw new InvalidOperationException("The volume probe must not run."))
        };
        await run.InitAsync();
        run.ConfiguredFolder = path ?? Path.Combine(run.Folder, "..", Path.GetFileName(run.Folder));

        await AssertRulingFolderRefusedAsync(run);
    }

    /// <summary>Refuses a missing folder and asks the volume probe before refusing it on a network volume.</summary>
    [Theory]
    [InlineData(AgentRunRootVolume.LocalFixedNtfs)]
    [InlineData(AgentRunRootVolume.Network)]
    public async Task Ruling_MissingFolder_ProbesVolumeAndRefusesListAndSaveWithoutCreatingFolder(AgentRunRootVolume volume)
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var missing = Path.Combine(run.Root, "missing-rulings");
        run.ConfiguredFolder = missing;
        var probedPaths = RecordRulingVolumeProbes(run, volume);

        await AssertRulingFolderRefusedAsync(run);

        Assert.Equal(new[] { missing, missing }, probedPaths);
        Assert.False(Path.Exists(missing));
    }

    /// <summary>Refuses a rulings folder below a Git checkout without writing into it.</summary>
    [Fact]
    public async Task Ruling_FolderInsideGitCheckout_RefusesListAndSaveWithoutChangingFolder()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var checkout = Path.Combine(run.Root, "checkout");
        Directory.CreateDirectory(Path.Combine(checkout, ".git"));
        var folder = Directory.CreateDirectory(Path.Combine(checkout, "data", "rulings")).FullName;
        run.ConfiguredFolder = folder;
        var probedPaths = RecordRulingVolumeProbes(run, AgentRunRootVolume.LocalFixedNtfs);

        await AssertRulingFolderRefusedAsync(run);

        Assert.Equal(new[] { folder, folder }, probedPaths);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    /// <summary>Keeps the folder path, other deck, and waiting entry private in successful save replies.</summary>
    [Theory]
    [InlineData("deck")]
    [InlineData("all")]
    public async Task Ruling_SaveWithOtherDeckAndWaitingEntry_OmitsPrivateMarkers(string scope)
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        run.SeedRuling(PrivateRulingDeck, PrivateRulingReason, waiting: true,
            savedBy: scope == "all" ? RulingSavedBy.Agent : RulingSavedBy.Owner);

        var result = await run.InvokeAsync(RulingFixture.SaveInput(scope));

        AssertOk(result, "ruling");
        AssertNoPrivateRulingMarkers(run, result);
    }

    /// <summary>Reports an I/O error during replacement as an unavailable rulings file.</summary>
    [Fact]
    public async Task Ruling_SaveWithIoFailure_ReportsUnavailableAndRecordsFailedSave()
    {
        using var run = new RulingFixture { BeforeReplace = () => throw new IOException("Simulated write failure.") };
        await run.InitAsync();
        run.SeedRuling(RulingFixture.DeckName, "Another card's ruling.", cardName: "Other card");
        var original = File.ReadAllBytes(run.SnapshotPath);

        var error = await Assert.ThrowsAsync<AgentCommandException>(() => run.RunHandlerAsync(RulingFixture.SaveInput()));

        Assert.Equal(AgentErrorCode.RulingsUnavailable, error.Code);
        Assert.Equal(UnwritableRulingsFile, error.Message);
        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
        Assert.Equal(AgentRulingSaveOutcome.Failed, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    /// <summary>Returns fixed errors for malformed rulings JSON and records the save as failed.</summary>
    [Fact]
    public async Task Ruling_MalformedRulingsFile_ReturnsPrivateErrorsAndRecordsFailedSave()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        SeedPrivateRuling(run);
        File.AppendAllText(run.SnapshotPath, PrivateRulingReason);
        var original = File.ReadAllBytes(run.SnapshotPath);

        await AssertPrivateRulingFileErrorsAsync(run);

        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
    }

    /// <summary>Returns fixed read and write errors when the snapshot path cannot be opened as a file.</summary>
    [Fact]
    public async Task Ruling_UnreadableSnapshotPath_ReturnsPrivateErrors()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        SeedPrivateRuling(run);
        // Why: A directory at the file path fails reliably even under an administrator account.
        var savedSnapshot = run.SnapshotPath + ".backup";
        File.Move(run.SnapshotPath, savedSnapshot);
        Directory.CreateDirectory(run.SnapshotPath);

        await AssertPrivateRulingFileErrorsAsync(run);

        Assert.Empty(Directory.EnumerateFileSystemEntries(run.SnapshotPath));
        Assert.True(File.Exists(savedSnapshot));
    }

    /// <summary>Returns fixed read and write errors while another handle exclusively locks the snapshot.</summary>
    [Fact]
    public async Task Ruling_LockedRulingsFile_ReturnsPrivateErrors()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        SeedPrivateRuling(run);
        var original = File.ReadAllBytes(run.SnapshotPath);

        using (File.Open(run.SnapshotPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await AssertPrivateRulingFileErrorsAsync(run);
        }

        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
    }

    /// <summary>Keeps a full-deck refusal private and leaves the existing snapshot intact.</summary>
    [Fact]
    public async Task Ruling_FullDeck_ReturnsPrivateWriteErrorAndRecordsFailedSave()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        SeedPrivateRuling(run);
        for (var i = 0; i < RulingRules.MaxRulingsPerDeck; i++)
        {
            run.SeedRuling(RulingFixture.DeckName, "An existing ruling.", cardName: $"Existing card {i}");
        }
        var original = File.ReadAllBytes(run.SnapshotPath);

        var result = await run.InvokeAsync(RulingFixture.SaveInput());

        AssertRulingsUnavailable(result, UnwritableRulingsFile);
        AssertNoPrivateRulingMarkers(run, result);
        Assert.Equal(AgentRulingSaveOutcome.Failed, Assert.Single(run.State.RulingSaves!).Outcome);
        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
    }

    private static async Task AssertRulingFolderRefusedAsync(RulingFixture run)
    {
        run.SeedRuling(RulingFixture.DeckName, RulingFixture.Reason);
        var original = File.ReadAllBytes(run.SnapshotPath);
        var entries = Directory.GetFileSystemEntries(run.Folder).Order(StringComparer.Ordinal).ToArray();

        foreach (var input in new[] { ListRulingsInput, RulingFixture.SaveInput() })
        {
            var error = await Assert.ThrowsAsync<AgentCommandException>(() => run.RunHandlerAsync(input));
            Assert.Equal(AgentErrorCode.RulingsUnavailable, error.Code);
            Assert.Equal(UnusableRulingsFolder, error.Message);
        }

        Assert.Equal(entries, Directory.GetFileSystemEntries(run.Folder).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
        Assert.Null(run.State.RulingSaves);
    }

    private static List<string> RecordRulingVolumeProbes(RulingFixture run, AgentRunRootVolume volume)
    {
        var paths = new List<string>();
        run.VolumeProbe = new RulingVolumeProbe(path =>
        {
            paths.Add(path);
            return volume;
        });
        return paths;
    }

    private static void SeedPrivateRuling(RulingFixture run) =>
        run.SeedRuling(PrivateRulingDeck, PrivateRulingReason, waiting: true);

    private static void AssertNoPrivateRulingMarkers(RulingFixture run, CommandResult reply)
    {
        var json = reply.Json.GetRawText();
        Assert.DoesNotContain(Path.GetFileName(run.Root), json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateRulingDeck, json, StringComparison.Ordinal);
        Assert.DoesNotContain(PrivateRulingReason, json, StringComparison.Ordinal);
    }

    private static async Task AssertPrivateRulingFileErrorsAsync(RulingFixture run)
    {
        var list = await run.InvokeAsync(ListRulingsInput);
        AssertRulingsUnavailable(list, UnreadableRulingsFile);
        AssertNoPrivateRulingMarkers(run, list);

        var save = await run.InvokeAsync(RulingFixture.SaveInput());
        AssertRulingsUnavailable(save, UnwritableRulingsFile);
        AssertNoPrivateRulingMarkers(run, save);
        Assert.Equal(AgentRulingSaveOutcome.Failed, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    private sealed class RulingVolumeProbe(Func<string, AgentRunRootVolume> getVolume) : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => getVolume(fullPath);
    }
}
