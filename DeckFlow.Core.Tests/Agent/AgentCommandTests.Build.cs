using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    [Theory]
    [InlineData(2, "NoEligibleRevision", AgentCommandExitCodes.Rejected)]
    [InlineData(1, "BudgetExhausted", AgentCommandExitCodes.Exhausted)]
    public async Task Finish_IncompleteBuild_ReturnsSavedDraftAndCounts(int proposals, string error, int exitCode)
    {
        using var run = BuildFixture(proposals);
        await run.InitAsync();
        var current = await ApplyBuildBatchAsync(run, run.InitialId, 25);
        var saved = Require(run.Store.ReadRevision(run.RunId, current));

        var result = await run.InvokeAsync("", "finish", run.RunId);

        AssertError(result, "finish", error, exitCode);
        var data = result.Json.GetProperty("data");
        Assert.Equal(26, data.GetProperty("totalCardCount").GetInt32());
        Assert.Equal(74, data.GetProperty("missingCardCount").GetInt32());
        var outcome = data.GetProperty("outcome");
        Assert.Equal(current, outcome.GetProperty("selectedRevisionId").GetGuid());
        Assert.False(outcome.GetProperty("isFinalized").GetBoolean());
        Assert.Equal(saved.Entries.OrderBy(card => card.Zone).ThenBy(card => card.CardId),
            outcome.GetProperty("decklist").Deserialize<AgentCardQuantity[]>(AgentCommandJson.Output));
    }

    [Fact]
    public async Task Rollback_AppliedBuildBatch_RestoresEarlierDraft()
    {
        using var run = BuildFixture();
        await run.InitAsync();
        var before = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        var current = await ApplyBuildBatchAsync(run, run.InitialId, 25);

        var applied = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        Assert.Equal(current, applied.GetProperty("decklistRevisionId").GetGuid());
        var added = Assert.Single(applied.GetProperty("decklist").EnumerateArray(),
            card => card.GetProperty("cardId").GetGuid() == Land);
        Assert.Equal(25, added.GetProperty("quantity").GetInt32());
        Assert.Equal(26, applied.GetProperty("decklist").EnumerateArray().Sum(card => card.GetProperty("quantity").GetInt32()));

        AssertOk(await run.InvokeAsync("", "rollback", run.RunId, current.ToString("D"), run.InitialId.ToString("D")),
            "rollback");

        var restored = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status").GetProperty("data");
        Assert.Equal(run.InitialId, restored.GetProperty("decklistRevisionId").GetGuid());
        Assert.Equal(before.GetProperty("decklist").GetRawText(), restored.GetProperty("decklist").GetRawText());
    }

    [Fact]
    public async Task Finish_CompletedBuild_FinalizesHundredCardDeck()
    {
        using var run = BuildFixture();
        await run.InitAsync();
        var current = run.InitialId;
        foreach (var quantity in new[] { 25, 25, 25, 24 })
        {
            current = await ApplyBuildBatchAsync(run, current, quantity);
        }

        var data = AssertOk(await run.InvokeAsync("", "finish", run.RunId), "finish").GetProperty("data");

        Assert.Equal(current, data.GetProperty("selectedRevisionId").GetGuid());
        var outcome = data.GetProperty("outcome");
        Assert.True(outcome.GetProperty("isFinalized").GetBoolean());
        Assert.Equal(100, outcome.GetProperty("decklist").EnumerateArray().Sum(card => card.GetProperty("quantity").GetInt32()));
    }

    [Fact]
    public async Task Discover_BuildRun_RejectsWithUnsupportedPool()
    {
        using var run = BuildFixture();
        await run.InitAsync();

        var result = await run.InvokeAsync("", "discover", run.RunId, run.InitialId.ToString("D"), "--role", "ramp");

        AssertError(result, "discover", "UnsupportedPool", AgentCommandExitCodes.Rejected);
    }

    [Fact]
    public async Task Observe_BuildCandidates_FiltersBoardToApprovedPool()
    {
        using var transport = new CandidateTransport(Page());
        using var run = CandidateRun(transport, pool: AgentPoolMode.ApprovedList, configure: spec => spec with
        {
            Mode = AgentMode.Build,
            ApprovedPool = [Card(Land, 99)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
            CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, Cut, Land)]
        });
        await run.InitAsync();

        var data = await ObserveCandidatesAsync(run);

        var source = Assert.Single(Sources(data));
        Assert.Equal("Maybeboard", Text(source, "kind"));
        var candidate = Assert.Single(Candidates(source));
        Assert.Equal(Land, candidate.GetProperty("canonicalCardId").GetGuid());
        Assert.True(candidate.GetProperty("inPool").GetBoolean());
        Assert.All(Sources(data).SelectMany(Candidates),
            card => Assert.Equal(Land, card.GetProperty("canonicalCardId").GetGuid()));
        Assert.Empty(transport.Requests);
    }

    private static Fixture BuildFixture(int proposals = 10) =>
        new(proposals: proposals, configureSpec: spec => spec with
        {
            Mode = AgentMode.Build,
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Card(Land, 99)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)]
        });

    private static async Task<Guid> ApplyBuildBatchAsync(Fixture run, Guid basis, int quantity)
    {
        var preview = AssertOk(await run.InvokeAsync(Change(basis, adds: [Card(Land, quantity)]), "preview", run.RunId),
            "preview");
        var applied = AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        return applied.GetProperty("revisionId").GetGuid();
    }
}
