using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string NoDeckNameMessage = "This run has no deck name, so it can only send every-deck suggestions (scope all).";
    private const string ListRulingsInput = """{"action":"list"}""";

    /// <summary>Lists the current deck's stored ruling with its reason under untrusted.</summary>
    [Fact]
    public async Task Ruling_ListNamedDeck_ReturnsItsRulingAndUntrustedReason()
    {
        using var run = new RulingFixture { IsSupervised = true };
        await run.InitAsync();
        run.SeedRuling(RulingFixture.DeckName, RulingFixture.Reason, waiting: true);
        var before = File.ReadAllBytes(run.SnapshotPath);
        Assert.DoesNotContain("\"savedBy\"", File.ReadAllText(run.SnapshotPath));

        var reply = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling");
        var data = reply.GetProperty("data");
        Assert.Equal(RulingFixture.DeckName, Text(data, "deckName"));
        var entry = Assert.Single(data.GetProperty("rulings").EnumerateArray());
        Assert.Equal(RulingFixture.CardName, Text(entry, "cardName"));
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(entry.GetProperty("add").EnumerateArray()).GetString());
        Assert.Empty(entry.GetProperty("remove").EnumerateArray());
        Assert.Equal(Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]).SavedAtUtc,
            entry.GetProperty("savedAtUtc").GetDateTimeOffset());
        Assert.True(entry.GetProperty("fromEveryDeckRuling").GetBoolean());
        Assert.Equal("owner", Text(entry, "savedBy"));
        AssertUntrustedRulingReason(reply, entry);
        Assert.Equal(before, File.ReadAllBytes(run.SnapshotPath));
    }

    /// <summary>Lists a ruling saved through the supervised command with agent provenance.</summary>
    [Fact]
    public async Task Ruling_ListAfterAgentSave_ReturnsAgentProvenance()
    {
        using var run = new RulingFixture { IsSupervised = true };
        await run.InitAsync();
        AssertOk(await run.InvokeAsync(RulingFixture.SaveInput()), "ruling");

        var data = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling").GetProperty("data");

        var entry = Assert.Single(data.GetProperty("rulings").EnumerateArray());
        Assert.Equal(RulingFixture.CardName, Text(entry, "cardName"));
        Assert.Equal("agent", Text(entry, "savedBy"));
    }

    /// <summary>Lists a named deck with no rulings and no rulings file.</summary>
    [Fact]
    public async Task Ruling_ListEmptyDeck_ReturnsEmptyListWithoutCreatingFile()
    {
        using var run = new RulingFixture();
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling").GetProperty("data");
        Assert.Equal(RulingFixture.DeckName, Text(data, "deckName"));
        Assert.Empty(data.GetProperty("rulings").EnumerateArray());
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Lists no rulings for a nameless run and explains the available scope.</summary>
    [Fact]
    public async Task Ruling_ListWithoutDeckName_ReturnsEmptyListAndEveryDeckNote()
    {
        using var run = new RulingFixture(deckName: null);
        await run.InitAsync();
        run.SeedRuling("other-deck", "Other deck reason.", waiting: true);

        var data = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling").GetProperty("data");
        Assert.Equal(JsonValueKind.Null, data.GetProperty("deckName").ValueKind);
        Assert.Empty(data.GetProperty("rulings").EnumerateArray());
        Assert.Equal(NoDeckNameMessage, Text(data, "note"));
    }

    /// <summary>Rejects a list request when the owner has not set the rulings folder.</summary>
    [Fact]
    public async Task Ruling_ListWithoutFolder_ReturnsFixedUnavailableError()
    {
        using var run = new RulingFixture { ConfiguredFolder = null };
        await run.InitAsync();

        AssertRulingsUnavailable(await run.InvokeAsync(ListRulingsInput),
            "Card rulings are not available for this run: no rulings folder is set.");
    }

    /// <summary>Rejects save fields on list before looking up the rulings folder.</summary>
    [Theory]
    [InlineData("""{"action":"list","cardId":"00000000-0000-0000-0000-000000000000"}""")]
    [InlineData("""{"action":"list","scope":"all"}""")]
    [InlineData("""{"action":"list","add":[]}""")]
    [InlineData("""{"action":"list","remove":[]}""")]
    [InlineData("""{"action":"list","reason":"Review."}""")]
    public async Task Ruling_ListWithSaveField_RejectsBeforeFolderCheck(string input)
    {
        using var run = new RulingFixture { ConfiguredFolder = null };
        await run.InitAsync();

        var result = await run.InvokeAsync(input);
        AssertError(result, "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal("List does not accept save fields.", Text(result.Json.GetProperty("error"), "message"));
        Assert.Null(run.State.RulingSaves);
    }

    /// <summary>Omits all other deck entries and waiting-list content from listing.</summary>
    [Fact]
    public async Task Ruling_ListWithOtherDeckAndWaitingRulings_ReportsOnlyRunDeck()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        run.SeedRuling(RulingFixture.DeckName, RulingFixture.Reason);
        run.SeedRuling(PrivateRulingDeck, PrivateRulingReason, "Private card", waiting: true);

        var result = await run.InvokeAsync(ListRulingsInput);
        var reply = AssertOk(result, "ruling");
        Assert.Single(reply.GetProperty("data").GetProperty("rulings").EnumerateArray());
        AssertNoPrivateRulingMarkers(run, result);
        Assert.DoesNotContain("Private card", reply.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>Writes a name-checked deck ruling and a saved record in schema version two.</summary>
    [Fact]
    public async Task Ruling_SaveForDeck_WritesDeckRulingAndSavedRecord()
    {
        using var run = new RulingFixture { IsSupervised = true };
        await run.InitAsync();

        var reply = AssertOk(await run.InvokeAsync(RulingFixture.SaveInput()), "ruling");
        var data = reply.GetProperty("data");
        var state = run.State;
        var saved = Assert.Single(state.RulingSaves!);
        Assert.Equal(2, state.SchemaVersion);
        Assert.Equal(AgentRulingSaveOutcome.Saved, saved.Outcome);
        Assert.Equal(AgentRulingSaveScope.Deck, saved.Scope);
        Assert.Equal(saved.SaveId, data.GetProperty("saveId").GetGuid());
        Assert.Equal(Cut, data.GetProperty("cardId").GetGuid());
        Assert.Equal(RulingFixture.CardName, Text(data, "cardName"));
        Assert.Equal(RulingFixture.DeckName, Text(data, "deckName"));
        Assert.Equal("deck", Text(data, "scope"));
        Assert.True(data.GetProperty("savedToDeck").GetBoolean());
        Assert.False(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.True(data.GetProperty("firstRulingForDeck").GetBoolean());
        Assert.False(data.GetProperty("replacedDeckRuling").GetBoolean());
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(data.GetProperty("add").EnumerateArray()).GetString());
        Assert.Empty(data.GetProperty("remove").EnumerateArray());
        AssertUntrustedRulingReason(reply, data);

        var snapshot = run.Rulings.Read();
        var ruling = Assert.Single(snapshot.Decks[RulingFixture.DeckName]);
        Assert.Equal(RulingFixture.CardName, ruling.Name);
        Assert.Equal(RulingFixture.Reason, ruling.Reason);
        Assert.True(ruling.NameChecked);
        Assert.False(ruling.FromEveryDeckRuling);
        Assert.Empty(snapshot.Suggestions);
    }

    /// <summary>Saves and returns normalized ruling content without retaining the input padding.</summary>
    [Fact]
    public async Task Ruling_SaveWithPaddedReasonAndRepeatedRoles_PersistsAndReturnsNormalizedContent()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var originalStateSize = new FileInfo(run.StatePath).Length;
        var padding = new string(' ', 100_000);
        var input = RulingFixture.SaveInput(reason: padding + RulingFixture.Reason + padding,
            add: [CutLabRoleKeys.Ramp, CutLabRoleKeys.Ramp], remove: [CutLabRoleKeys.Draw, CutLabRoleKeys.Draw]);

        var reply = AssertOk(await run.InvokeAsync(input), "ruling");
        var data = reply.GetProperty("data");
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(data.GetProperty("add").EnumerateArray()).GetString());
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(data.GetProperty("remove").EnumerateArray()).GetString());
        AssertUntrustedRulingReason(reply, data);

        var record = Assert.Single(run.State.RulingSaves!);
        Assert.Equal(RulingFixture.Reason, record.Reason);
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(record.RolesAdded));
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(record.RolesRemoved));
        Assert.True(new FileInfo(run.StatePath).Length <= originalStateSize + 4_096);

        var ruling = Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]);
        Assert.Equal(RulingFixture.Reason, ruling.Reason);
        Assert.Equal(CutLabRoleKeys.Ramp, Assert.Single(ruling.Add));
        Assert.Equal(CutLabRoleKeys.Draw, Assert.Single(ruling.Remove));
    }

    /// <summary>Reports deck replacement without disclosing the previous entry's reason.</summary>
    [Fact]
    public async Task Ruling_SaveOverAgentDeckRuling_ReportsReplacementWithoutOldReason()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        AssertOk(await run.InvokeAsync(RulingFixture.SaveInput(reason: "Previous deck reason.")), "ruling");

        var reply = AssertOk(await run.InvokeAsync(RulingFixture.SaveInput()), "ruling");
        var data = reply.GetProperty("data");
        Assert.True(data.GetProperty("replacedDeckRuling").GetBoolean());
        Assert.False(data.GetProperty("firstRulingForDeck").GetBoolean());
        Assert.DoesNotContain("Previous deck reason.", reply.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(RulingFixture.Reason, Assert.Single(run.Rulings.Read().Decks[RulingFixture.DeckName]).Reason);
    }

    /// <summary>Reports an owner refusal and leaves a failed record without affecting later lists.</summary>
    [Fact]
    public async Task Ruling_SaveOverOwnerDeckRuling_RefusesAndKeepsOwnerRuling()
    {
        using var run = new RulingFixture { IsSupervised = true };
        await run.InitAsync();
        run.SeedRuling(RulingFixture.DeckName, "Owner deck reason.");
        var original = File.ReadAllBytes(run.SnapshotPath);

        var result = await run.InvokeAsync(RulingFixture.SaveInput());

        AssertError(result, "ruling", nameof(AgentErrorCode.OwnerRulingProtected), AgentCommandExitCodes.Rejected);
        Assert.Equal("The owner saved a ruling for this card in this deck, and only the owner can change it.",
            Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
        var failed = Assert.Single(run.State.RulingSaves!);
        Assert.Equal(AgentRulingSaveOutcome.Failed, failed.Outcome);

        var reply = AssertOk(await run.InvokeAsync(ListRulingsInput), "ruling");
        var entry = Assert.Single(reply.GetProperty("data").GetProperty("rulings").EnumerateArray());
        Assert.Equal(RulingFixture.CardName, Text(entry, "cardName"));
        Assert.Equal("owner", Text(entry, "savedBy"));
        Assert.Equal(AgentRulingSaveOutcome.Failed, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    /// <summary>Reports the waiting-list refusal and records the failed save without changing the owner's ruling.</summary>
    [Fact]
    public async Task Ruling_SaveAllOverOwnerWaitingRuling_RefusesAndKeepsOwnerRuling()
    {
        using var run = new RulingFixture { IsSupervised = true };
        await run.InitAsync();
        run.SeedRuling(null, "Owner waiting-list reason.", waiting: true);
        var original = File.ReadAllBytes(run.SnapshotPath);

        var result = await run.InvokeAsync(RulingFixture.SaveInput(scope: "all"));

        AssertError(result, "ruling", nameof(AgentErrorCode.OwnerRulingProtected), AgentCommandExitCodes.Rejected);
        Assert.Equal("The owner saved a ruling for this card on the every-deck waiting list, and only the owner can change it.",
            Text(result.Json.GetProperty("error"), "message"));
        Assert.Equal(original, File.ReadAllBytes(run.SnapshotPath));
        var failed = Assert.Single(run.State.RulingSaves!);
        Assert.Equal(AgentRulingSaveOutcome.Failed, failed.Outcome);
    }

    /// <summary>Requires a deck name for deck scope before recording a save attempt.</summary>
    [Fact]
    public async Task Ruling_SaveForDeckWithoutDeckName_RejectsBeforeWriting()
    {
        using var run = new RulingFixture(deckName: null);
        await run.InitAsync();

        AssertRulingsUnavailable(await run.InvokeAsync(RulingFixture.SaveInput()),
            NoDeckNameMessage);
        Assert.Null(run.State.RulingSaves);
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Rejects a card id that is absent from the run's current decklist.</summary>
    [Fact]
    public async Task Ruling_SaveForCardOutsideCurrentDeck_RejectsBeforeWriting()
    {
        using var run = new RulingFixture();
        await run.InitAsync();

        var result = await run.InvokeAsync(RulingFixture.SaveInput(cardId: Guid.NewGuid()));
        AssertError(result, "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal("The card id is not in the run's current decklist.", Text(result.Json.GetProperty("error"), "message"));
        Assert.Null(run.State.RulingSaves);
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Preserves the rulings file byte for byte when the run is finalized.</summary>
    [Fact]
    public async Task Ruling_SaveOnFinalizedRun_RejectsWithoutChangingRulingsFile()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        run.SeedRuling(RulingFixture.DeckName, "Original ruling.");
        var before = File.ReadAllBytes(run.SnapshotPath);
        Assert.Null(FinishRulingTestRevision(run, run.Store).Error);

        AssertError(await run.InvokeAsync(RulingFixture.SaveInput()), "ruling", nameof(AgentErrorCode.RunFinalized),
            AgentCommandExitCodes.Rejected);
        Assert.Equal(before, File.ReadAllBytes(run.SnapshotPath));
        Assert.Null(run.State.RulingSaves);
    }

    /// <summary>Writes both the waiting suggestion and the run deck copy for every-deck scope.</summary>
    [Fact]
    public async Task Ruling_SaveForAllWithDeckName_WritesWaitingListAndDeckCopy()
    {
        using var run = new RulingFixture();
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync(RulingFixture.SaveInput(scope: "all")), "ruling").GetProperty("data");
        Assert.Equal("all", Text(data, "scope"));
        Assert.True(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.True(data.GetProperty("savedToDeck").GetBoolean());
        var snapshot = run.Rulings.Read();
        var waiting = Assert.Single(snapshot.Suggestions);
        Assert.Equal(RulingFixture.DeckName, waiting.DeckName);
        Assert.True(waiting.NameChecked);
        Assert.True(Assert.Single(snapshot.Decks[RulingFixture.DeckName]).FromEveryDeckRuling);
    }

    /// <summary>Writes an every-deck suggestion without creating a deck copy for a nameless run.</summary>
    [Fact]
    public async Task Ruling_SaveForAllWithoutDeckName_WritesOnlyWaitingList()
    {
        using var run = new RulingFixture(deckName: null);
        await run.InitAsync();

        var data = AssertOk(await run.InvokeAsync(RulingFixture.SaveInput(scope: "all")), "ruling").GetProperty("data");
        Assert.Equal(JsonValueKind.Null, data.GetProperty("deckName").ValueKind);
        Assert.True(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.False(data.GetProperty("savedToDeck").GetBoolean());
        var snapshot = run.Rulings.Read();
        Assert.Empty(snapshot.Decks);
        Assert.Null(Assert.Single(snapshot.Suggestions).DeckName);
    }

    /// <summary>Returns the same save payload apart from its unique id when another deck seeded the waiting list.</summary>
    [Fact]
    public async Task Ruling_SaveWithExistingWaitingEntry_DoesNotDiscloseWaitingReplacement()
    {
        using var withoutWaiting = new RulingFixture();
        using var withWaiting = new RulingFixture();
        await withoutWaiting.InitAsync();
        await withWaiting.InitAsync();
        var input = RulingFixture.SaveInput(scope: "all");
        var first = AssertOk(await withoutWaiting.InvokeAsync(input), "ruling").GetProperty("data");
        withWaiting.SeedRuling("other-deck", "Private waiting reason.", waiting: true, savedBy: RulingSavedBy.Agent);

        var reply = AssertOk(await withWaiting.InvokeAsync(input), "ruling");
        var second = reply.GetProperty("data");
        Assert.NotEqual(first.GetProperty("saveId").GetGuid(), second.GetProperty("saveId").GetGuid());
        var firstPayload = JsonNode.Parse(first.GetRawText())!.AsObject();
        var secondPayload = JsonNode.Parse(second.GetRawText())!.AsObject();
        Assert.True(firstPayload.Remove("saveId"));
        Assert.True(secondPayload.Remove("saveId"));
        Assert.True(JsonNode.DeepEquals(firstPayload, secondPayload));
        Assert.DoesNotContain("other-deck", reply.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Private waiting reason.", reply.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>Rejects unknown fields and actions before checking the folder.</summary>
    [Theory]
    [InlineData("""{"action":"list","unknown":true}""")]
    [InlineData("""{"action":"remove"}""")]
    public async Task Ruling_UnknownInputWithoutFolder_ReturnsMalformedInput(string input)
    {
        using var run = new RulingFixture { ConfiguredFolder = null };
        await run.InitAsync();

        AssertError(await run.InvokeAsync(input), "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Null(run.State.RulingSaves);
    }

    /// <summary>Rejects invalid roles and reasons without starting a save.</summary>
    [Theory]
    [InlineData("bad role", "The role 'unknown-role' is not editable.")]
    [InlineData("overlapping roles", "The same role cannot appear in both add and remove.")]
    [InlineData("long reason", "The ruling reason must be one line of at most 300 characters.")]
    [InlineData("multiline reason", "The ruling reason must be one line of at most 300 characters.")]
    public async Task Ruling_InvalidSaveFields_ReturnsRuleMessageWithoutWriting(string scenario, string expected)
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        var result = await run.InvokeAsync(InvalidRulingSaveInput(scenario));
        AssertError(result, "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal(expected + " Nothing was saved.", Text(result.Json.GetProperty("error"), "message"));
        Assert.Null(run.State.RulingSaves);
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Returns the role or reason error even when no rulings folder is configured.</summary>
    [Theory]
    [InlineData("bad role", "The role 'unknown-role' is not editable.")]
    [InlineData("overlapping roles", "The same role cannot appear in both add and remove.")]
    [InlineData("long reason", "The ruling reason must be one line of at most 300 characters.")]
    [InlineData("multiline reason", "The ruling reason must be one line of at most 300 characters.")]
    [InlineData("empty role lists", "The ruling must add or remove at least one role.")]
    public async Task Ruling_InvalidSaveFieldsWithoutFolder_ReturnsRuleMessageWithoutWriting(string scenario, string expected)
    {
        using var run = new RulingFixture { ConfiguredFolder = null };
        await run.InitAsync();

        var result = await run.InvokeAsync(InvalidRulingSaveInput(scenario));
        AssertError(result, "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal(expected + " Nothing was saved.", Text(result.Json.GetProperty("error"), "message"));
        Assert.Null(run.State.RulingSaves);
        Assert.False(File.Exists(run.SnapshotPath));
    }

    /// <summary>Rejects ruling input over the shared 256 KiB limit.</summary>
    [Fact]
    public async Task Ruling_InputExceedsLimit_ReturnsMalformedInput()
    {
        using var run = new RulingFixture();
        await run.InitAsync();

        var result = await run.InvokeAsync(new string(' ', 256 * 1024) + ListRulingsInput);
        AssertError(result, "ruling", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal("The ruling input exceeds 256 KiB.", Text(result.Json.GetProperty("error"), "message"));
    }

    /// <summary>Reads typed ruling input from a named file in the session input directory.</summary>
    [Fact]
    public async Task Ruling_InputFromFile_SavesTypedRuling()
    {
        using var run = new RulingFixture();
        await run.InitAsync();
        run.WriteFile("ruling.json", RulingFixture.SaveInput());

        AssertOk(await run.InvokeAsync("", "--input", "ruling.json"), "ruling");
        Assert.Equal(AgentRulingSaveOutcome.Saved, Assert.Single(run.State.RulingSaves!).Outcome);
    }

    /// <summary>Uses the shared dispatcher rule to reject a run id outside the session.</summary>
    [Fact]
    public async Task Ruling_RunIdOutsideSession_ReturnsRunIdRejection()
    {
        using var run = new RulingFixture { SessionRunId = Guid.NewGuid().ToString("D") };
        await run.InitAsync();

        var result = await run.InvokeAsync(ListRulingsInput);
        AssertError(result, "ruling", nameof(AgentErrorCode.InvalidRunInput), AgentCommandExitCodes.Rejected);
        Assert.Equal("The requested run ID does not match DECKFLOW_AGENT_RUN_ID for this session.",
            Text(result.Json.GetProperty("error"), "message"));
    }

    private static void AssertRulingsUnavailable(CommandResult result, string message)
    {
        AssertError(result, "ruling", nameof(AgentErrorCode.RulingsUnavailable), AgentCommandExitCodes.Rejected);
        Assert.Equal(message, Text(result.Json.GetProperty("error"), "message"));
    }

    private static string InvalidRulingSaveInput(string scenario) => scenario switch
    {
        "bad role" => RulingFixture.SaveInput(add: ["unknown-role"]),
        "overlapping roles" => RulingFixture.SaveInput(remove: [CutLabRoleKeys.Ramp]),
        "long reason" => RulingFixture.SaveInput(reason: new string('x', 301)),
        "multiline reason" => RulingFixture.SaveInput(reason: "First line.\nSecond line."),
        "empty role lists" => RulingFixture.SaveInput(add: [], remove: []),
        _ => throw new ArgumentOutOfRangeException(nameof(scenario))
    };

    private static void AssertUntrustedRulingReason(JsonElement reply, JsonElement ruling)
    {
        Assert.Equal(RulingFixture.Reason, Text(ruling.GetProperty("untrusted"), "reason"));
        var trusted = reply.GetRawText().Replace(ruling.GetProperty("untrusted").GetRawText(), "{}", StringComparison.Ordinal);
        Assert.DoesNotContain(RulingFixture.Reason, trusted, StringComparison.Ordinal);
    }
}
