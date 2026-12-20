using System.Net;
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
        using var run = CandidateRun(transport, authorized: false, pool: AgentPoolMode.ApprovedList, configure: spec => spec with
        {
            Mode = AgentMode.Build,
            ApprovedPool = [Card(Land, 99)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
            CandidateBoards = [Board(AgentCandidateBoardKind.Maybeboard, Cut, Land)]
        });
        await run.InitAsync();

        var data = await ObserveCandidatesAsync(run);

        var sources = Sources(data);
        Assert.Equal(2, sources.Length);
        var source = sources[0];
        Assert.Equal("Maybeboard", Text(source, "kind"));
        var candidate = Assert.Single(Candidates(source));
        Assert.Equal(Land, candidate.GetProperty("canonicalCardId").GetGuid());
        Assert.True(candidate.GetProperty("inPool").GetBoolean());
        Assert.All(Sources(data).SelectMany(Candidates),
            card => Assert.Equal(Land, card.GetProperty("canonicalCardId").GetGuid()));
        Assert.Equal("Edhrec", Text(sources[1], "kind"));
        Assert.Equal("NotAuthorized", Text(sources[1], "status"));
        Assert.Contains("commander-name access is not authorized", Text(sources[1], "note"));
        Assert.Empty(Candidates(sources[1]));
        Assert.Equal("build-pool-candidates-v2", Text(data.GetProperty("fingerprint"), "localVersion"));
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task Observe_BuildCandidates_FiltersEdhrecToApprovedPool()
    {
        using var transport = new CandidateTransport((uri, _) => uri.AbsolutePath.EndsWith("/optimized.json", StringComparison.Ordinal)
            ? Response("", HttpStatusCode.NotFound)
            : Response(Page(List("Top Cards", Row("Outside Pool", 9, 10), Row("Fixture Consider", 8, 10)))));
        using var run = CandidateRun(transport, bracket: 4, pool: AgentPoolMode.ApprovedList, configure: spec => spec with
        {
            Mode = AgentMode.Build,
            ApprovedPool = [Card(BoardCard), Card(OtherBoardCard)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)]
        });
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var sources = Sources(evidence);
        Assert.Equal(2, sources.Length);
        Assert.Equal("Maybeboard", Text(sources[0], "kind"));
        var source = sources[1];
        Assert.Equal("Edhrec", Text(source, "kind"));
        Assert.Equal("unfiltered", Text(source, "page"));
        Assert.Equal("bracket page failed", Text(source, "fallbackReason"));
        var candidate = Assert.Single(Candidates(source));
        Assert.Equal("Fixture Consider", Text(candidate, "cardName"));
        Assert.Equal(OtherBoardCard, CandidateId(candidate));
        Assert.True(candidate.GetProperty("inPool").GetBoolean());
        Assert.Equal(1, candidate.GetProperty("rank").GetInt32());
        Assert.Equal(nameof(AgentEvidenceCompleteness.Complete), Text(evidence, "completeness"));

        run.Clock.Now = run.Clock.Now.AddSeconds(30);
        var reused = await ObserveCandidatesAsync(run);
        Assert.Equal(Text(evidence, "evidenceId"), Text(reused, "reusedEvidenceId"));
        run.Clock.Now = run.Clock.Now.AddSeconds(31);
        var refreshed = await ObserveCandidatesAsync(run);
        Assert.NotEqual(Text(evidence, "observedAt"), Text(refreshed, "observedAt"));
        Assert.Equal(4, transport.Requests.Count);
        Assert.Collection(transport.Requests.Take(2),
            uri =>
            {
                Assert.Equal("json.edhrec.com", uri.Host);
                Assert.EndsWith("/optimized.json", uri.AbsolutePath);
            },
            uri =>
            {
                Assert.Equal("json.edhrec.com", uri.Host);
                Assert.Equal("/pages/commanders/fixture-commander.json", uri.AbsolutePath);
            });
    }

    [Fact]
    public async Task Observe_BuildCandidates_SkipsNameResolutionOutsideApprovedPool()
    {
        using var transport = new CandidateTransport(Page(List("New Cards", Row("Unresolved Outside Pool"))));
        using var run = CandidateRun(transport, pool: AgentPoolMode.ApprovedList,
            scryfallData: [AgentProviderData.CardId, AgentProviderData.CardName], configure: spec => spec with
            {
                Mode = AgentMode.Build,
                ApprovedPool = [Card(Land, 99)],
                InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
                CandidateBoards = null
            });
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        Assert.Equal(nameof(AgentEvidenceStatus.NoData), Text(evidence, "status"));
        var source = Assert.Single(Sources(evidence));
        Assert.Equal("Edhrec", Text(source, "kind"));
        Assert.Equal("Empty", Text(source, "status"));
        Assert.Empty(Candidates(source));
        Assert.Equal("json.edhrec.com", Assert.Single(transport.Requests).Host);
        Assert.Empty(transport.CollectionRequests);
    }

    [Fact]
    public async Task Observe_BuildCandidates_KeepsBoardEntryAndExcludesCardsInDeck()
    {
        using var transport = new CandidateTransport(Page(List("Top Cards",
            Row("Fixture Maybe"), Row("Island"), Row("Fixture Commander"), Row("Fixture Consider"))));
        using var run = CandidateRun(transport, pool: AgentPoolMode.ApprovedList, configure: spec => spec with
        {
            Mode = AgentMode.Build,
            ApprovedPool = [Card(BoardCard), Card(Land, 99), Card(OtherBoardCard)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Land)]
        });
        await run.InitAsync();

        var sources = Sources(await ObserveCandidatesAsync(run));
        Assert.Equal(2, sources.Length);
        Assert.Equal(new[] { "Fixture Maybe" }, Names(sources[0]));
        Assert.Equal(new[] { "Fixture Consider" }, Names(sources[1]));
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
