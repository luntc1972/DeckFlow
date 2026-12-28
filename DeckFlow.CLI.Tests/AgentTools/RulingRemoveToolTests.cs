using System.Text.Json;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Tests removal of waiting entries, deck rulings and copies.</summary>
public sealed class RulingRemoveToolTests
{
    /// <summary>Checks that all-scope removal deletes the waiting entry and copy but preserves a deck-only ruling.</summary>
    [Fact]
    public async Task Remove_AllScope_RemovesWaitingEntryAndCopyAndKeepsDeckOnlyRuling()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha", waiting: true);
        fixture.Save("Sol Ring", "beta");

        var data = RulingToolTestFixture.AssertSuccess(
            await fixture.InvokeAsync("ruling-remove --card \"Sol Ring\" --scope all"));

        Assert.Equal(fixture.FolderPath, data.GetProperty("rulingsFolder").GetString());
        Assert.Equal("Sol Ring", data.GetProperty("removedWaitingEntry").GetProperty("exception")
            .GetProperty("name").GetString());
        Assert.Equal("alpha", Assert.Single(data.GetProperty("removedDeckNames").EnumerateArray()).GetString());
        var snapshot = fixture.Store.Read();
        Assert.Empty(snapshot.Suggestions);
        Assert.False(snapshot.Decks.ContainsKey("alpha"));
        var remaining = Assert.Single(snapshot.Decks["beta"]);
        Assert.Equal("Sol Ring", remaining.Name);
        Assert.False(remaining.FromEveryDeckRuling);
    }

    /// <summary>Checks that deck-scope removal preserves the waiting entry and warns about it.</summary>
    [Fact]
    public async Task Remove_DeckCopy_PreservesWaitingEntryAndWarns()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha", waiting: true);

        var result = await fixture.InvokeAsync("ruling-remove --card \"Sol Ring\" --scope deck --deck-name alpha");

        var data = RulingToolTestFixture.AssertSuccess(result);
        Assert.Equal("alpha", Assert.Single(data.GetProperty("removedDeckNames").EnumerateArray()).GetString());
        Assert.Equal("The every-deck ruling for this card is still on the waiting list.",
            Assert.Single(result.Envelope.GetProperty("warnings").EnumerateArray()).GetString());
        var snapshot = fixture.Store.Read();
        Assert.Empty(snapshot.Decks);
        Assert.Equal("Sol Ring", Assert.Single(snapshot.Suggestions).Exception.Name);
    }

    /// <summary>Checks that card matching ignores case.</summary>
    [Fact]
    public async Task Remove_CardWithDifferentCase_RemovesMatchingRuling()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha");

        var result = await fixture.InvokeAsync("ruling-remove --card \"sOL rING\" --scope deck --deck-name alpha");

        RulingToolTestFixture.AssertSuccess(result);
        Assert.Empty(fixture.Store.Read().Decks);
        Assert.Empty(result.Envelope.GetProperty("warnings").EnumerateArray());
    }

    /// <summary>Checks that an invalid scope is refused and preserves both copies of the ruling.</summary>
    [Fact]
    public async Task Remove_InvalidScope_RefusesAndPreservesWaitingEntryAndDeckCopy()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha", waiting: true);
        const string expected = "The scope must be deck or all. Nothing was changed.";

        RulingToolTestFixture.AssertInputError(
            await fixture.InvokeAsync("ruling-remove --card \"Sol Ring\" --scope bogus"), expected);
        RulingToolTestFixture.AssertInputError(
            await fixture.InvokeAsync("ruling-remove --card \"Sol Ring\" --scope bogus --deck-name alpha"), expected);

        var snapshot = fixture.Store.Read();
        Assert.Equal("Sol Ring", Assert.Single(snapshot.Suggestions).Exception.Name);
        var copy = Assert.Single(snapshot.Decks["alpha"]);
        Assert.Equal("Sol Ring", copy.Name);
        Assert.True(copy.FromEveryDeckRuling);
    }

    /// <summary>Checks that an absent ruling and invalid scope/deck combinations leave files unchanged.</summary>
    [Fact]
    public async Task Remove_NoMatchOrInvalidDeckOption_RefusesWithoutChangingFiles()
    {
        using var fixture = new RulingToolTestFixture();
        fixture.Save("Sol Ring", "alpha", waiting: true);
        var originalFiles = Directory.GetFiles(fixture.FolderPath).Order(StringComparer.Ordinal).ToArray();
        var originalContents = originalFiles.Select(File.ReadAllBytes).ToArray();
        (string Arguments, string Message)[] cases =
        [
            ("--card Island --scope all", "No ruling for 'Island' was found. Nothing was changed."),
            ("--card \"Sol Ring\" --scope deck", "A deck name is required for a deck ruling. Nothing was changed."),
            ("--card \"Sol Ring\" --scope all --deck-name alpha",
                "A deck name is not allowed with --scope all. Nothing was changed.")
        ];

        foreach (var (arguments, message) in cases)
        {
            RulingToolTestFixture.AssertInputError(await fixture.InvokeAsync($"ruling-remove {arguments}"), message);
            Assert.Equal(originalFiles, Directory.GetFiles(fixture.FolderPath).Order(StringComparer.Ordinal));
            for (int i = 0; i < originalFiles.Length; i++)
            {
                Assert.Equal(originalContents[i], File.ReadAllBytes(originalFiles[i]));
            }
        }
    }

    /// <summary>Checks that the real host looks up an at-prefixed card name as written.</summary>
    [Fact]
    public async Task Remove_RealHostWithAtPrefixedCard_ReportsMissingRuling()
    {
        using var fixture = new RulingToolTestFixture();
        using var dataFolder = new RulingsTestFolder();
        using var stdout = new StringWriter();
        var exitCode = await RulingToolTestFixture.InvokeRealHostAsync(stdout, "ruling-remove", dataFolder.Path, fixture.FolderPath,
            ["--card", "@Island", "--scope", "deck", "--deck-name", "x"]);

        using var json = JsonDocument.Parse(stdout.ToString());
        RulingToolTestFixture.AssertInputError((exitCode, json.RootElement),
            "No ruling for '@Island' was found. Nothing was changed.");
    }
}
