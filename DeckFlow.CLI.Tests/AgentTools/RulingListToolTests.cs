using System.Text.Json;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Tests the local ruling-list command and the shared host and folder contracts.</summary>
public sealed class RulingListToolTests
{
    /// <summary>Checks that an empty folder produces a successful empty list.</summary>
    [Fact]
    public async Task List_EmptyFolder_ReturnsEmptyLists()
    {
        using var fixture = new RulingToolTestFixture();

        var data = RulingToolTestFixture.AssertSuccess(await fixture.InvokeAsync("ruling-list"));

        Assert.Equal(fixture.FolderPath, data.GetProperty("rulingsFolder").GetString());
        Assert.Empty(data.GetProperty("waitingList").EnumerateArray());
        Assert.Empty(data.GetProperty("deckNames").EnumerateArray());
        Assert.False(data.TryGetProperty("deckRulings", out _));
    }

    /// <summary>Checks the waiting entry, sorted deck names and rulings for one deck after three saves.</summary>
    [Fact]
    public async Task List_ThreeSavesAcrossTwoDecks_ReturnsWaitingEntryAndNamedDeckRulings()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Island", "zeta");
        fixture.Save("Sol Ring", "alpha", waiting: true);
        fixture.Save("Arcane Signet", "alpha");

        var data = RulingToolTestFixture.AssertSuccess(await fixture.InvokeAsync("ruling-list --deck-name ALPHA"));

        Assert.Equal(new[] { "alpha", "zeta" }, data.GetProperty("deckNames").EnumerateArray()
            .Select(name => name.GetString()));
        var waiting = Assert.Single(data.GetProperty("waitingList").EnumerateArray());
        AssertRulingFields(waiting.GetProperty("exception"), "Sol Ring");
        Assert.Equal(RulingToolTestFixture.SavedAt, waiting.GetProperty("savedAtUtc").GetDateTimeOffset());
        Assert.Equal("alpha", waiting.GetProperty("deckName").GetString());
        Assert.True(waiting.GetProperty("nameChecked").GetBoolean());

        Assert.Collection(data.GetProperty("deckRulings").EnumerateArray()
                .OrderBy(ruling => ruling.GetProperty("name").GetString(), StringComparer.Ordinal),
            ruling => AssertDeckRuling(ruling, "Arcane Signet", fromEveryDeck: false),
            ruling => AssertDeckRuling(ruling, "Sol Ring", fromEveryDeck: true));
    }

    /// <summary>Checks both savers are shown on the correct waiting and deck entries.</summary>
    [Fact]
    public async Task List_MixedSavers_ShowsProvenanceForWaitingAndDeckRulings()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha", waiting: true);
        fixture.Save("Arcane Signet", "alpha", waiting: true, savedBy: RulingSavedBy.Agent);

        var data = RulingToolTestFixture.AssertSuccess(await fixture.InvokeAsync("ruling-list --deck-name alpha"));

        var waiting = data.GetProperty("waitingList").EnumerateArray().ToDictionary(
            entry => entry.GetProperty("exception").GetProperty("name").GetString()!,
            entry => entry.GetProperty("savedBy").GetString());
        var deck = data.GetProperty("deckRulings").EnumerateArray().ToDictionary(
            entry => entry.GetProperty("name").GetString()!,
            entry => entry.GetProperty("savedBy").GetString());
        Assert.Equal("owner", waiting["Sol Ring"]);
        Assert.Equal("agent", waiting["Arcane Signet"]);
        Assert.Equal("owner", deck["Sol Ring"]);
        Assert.Equal("agent", deck["Arcane Signet"]);
    }

    /// <summary>Checks the empty deck list and warning for an unknown deck.</summary>
    [Fact]
    public async Task List_UnknownDeck_ReturnsEmptyDeckRulingsAndWarning()
    {
        using var fixture = new RulingToolTestFixture();

        var result = await fixture.InvokeAsync("ruling-list --deck-name unknown");

        var data = RulingToolTestFixture.AssertSuccess(result);
        Assert.Empty(data.GetProperty("deckRulings").EnumerateArray());
        Assert.Equal("No rulings are saved for deck 'unknown'.",
            Assert.Single(result.Envelope.GetProperty("warnings").EnumerateArray()).GetString());
    }

    /// <summary>Checks that both commands reject missing folders and folders in Git checkouts.</summary>
    [Fact]
    public async Task Invoke_MissingFolderOrGitCheckout_RefusesBothCommands()
    {
        using var fixture = new RulingToolTestFixture();
        string[] commands = ["ruling-list", "ruling-remove --card Island --scope all"];
        foreach (string command in commands)
        {
            RulingToolTestFixture.AssertInputError(await fixture.InvokeAsync(command, includeFolder: false),
                "Specify an existing rulings folder with --rulings-dir or DECKFLOW_RULINGS_DIR.");
        }

        Directory.CreateDirectory(Path.Combine(fixture.FolderPath, ".git"));
        foreach (string command in commands)
        {
            RulingToolTestFixture.AssertInputError(await fixture.InvokeAsync(command),
                "The rulings folder must be outside every Git checkout.");
        }

        Assert.Empty(Directory.EnumerateFiles(fixture.FolderPath));
    }

    /// <summary>Checks that the real host runs both commands without a category knowledge database.</summary>
    [Fact]
    public async Task Invoke_RealHostWithoutKnowledge_ListsAndReturnsRemovalInputError()
    {
        using var dataFolder = new RulingsTestFolder();
        using var rulingsFolder = new RulingsTestFolder();
        var listResult = await RulingToolTestFixture.InvokeRealHostAsync("ruling-list", dataFolder.Path, rulingsFolder.Path);
        var data = RulingToolTestFixture.AssertSuccess(listResult);
        Assert.Empty(data.GetProperty("waitingList").EnumerateArray());

        var removeResult = await RulingToolTestFixture.InvokeRealHostAsync("ruling-remove", dataFolder.Path, rulingsFolder.Path,
            ["--card", "Island", "--scope", "all"]);
        RulingToolTestFixture.AssertInputError(removeResult,
            "No ruling for 'Island' was found. Nothing was changed.");
        Assert.False(File.Exists(Path.Combine(rulingsFolder.Path, "cutlab-rulings.json")));
    }

    private static void AssertRulingFields(JsonElement ruling, string card)
    {
        Assert.Equal(card, ruling.GetProperty("name").GetString());
        Assert.Equal("ramp", Assert.Single(ruling.GetProperty("add").EnumerateArray()).GetString());
        Assert.Equal("wincons", Assert.Single(ruling.GetProperty("remove").EnumerateArray()).GetString());
        Assert.Equal("Counts as ramp.", ruling.GetProperty("reason").GetString());
    }

    private static void AssertDeckRuling(JsonElement ruling, string card, bool fromEveryDeck)
    {
        AssertRulingFields(ruling, card);
        Assert.Equal(RulingToolTestFixture.SavedAt, ruling.GetProperty("savedAtUtc").GetDateTimeOffset());
        Assert.True(ruling.GetProperty("nameChecked").GetBoolean());
        Assert.Equal(fromEveryDeck, ruling.GetProperty("fromEveryDeckRuling").GetBoolean());
    }
}
