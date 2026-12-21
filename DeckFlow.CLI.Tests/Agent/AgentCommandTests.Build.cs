using System.Net;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration.CategoryKnowledgeApi;
using DeckFlow.Core.Knowledge.Discovery;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    [Theory]
    [InlineData(AgentGoalKind.Castability, AgentGoalUnit.PercentagePoints, AgentGoalDirection.Increase, null)]
    [InlineData(AgentGoalKind.Castability, AgentGoalUnit.PercentagePoints, AgentGoalDirection.Decrease, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalUnit.Count, AgentGoalDirection.Increase, "draw")]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalUnit.Count, AgentGoalDirection.Decrease, "draw")]
    [InlineData(AgentGoalKind.Bracket, AgentGoalUnit.Count, AgentGoalDirection.Increase, null)]
    [InlineData(AgentGoalKind.Bracket, AgentGoalUnit.Count, AgentGoalDirection.Decrease, null)]
    public async Task Init_BuildWithUnboundedDirectionalGoal_RejectsWithoutStoringRun(
        AgentGoalKind kind, AgentGoalUnit unit, AgentGoalDirection direction, string? subject)
    {
        using var run = BuildFixture(goals: [new AgentGoal
        {
            Kind = kind,
            Unit = unit,
            Subject = subject,
            Direction = direction
        }]);

        AssertError(await run.InvokeAsync("", "init", run.SpecPath, run.BudgetPath),
            "init", "UnsupportedGoal", AgentCommandExitCodes.Rejected);
        Assert.False(Directory.Exists(Path.Combine(run.Root, "agent-runs")));
    }

    [Theory]
    [InlineData(AgentGoalKind.Castability, AgentGoalUnit.PercentagePoints, AgentGoalDirection.Increase, 40, null, null)]
    [InlineData(AgentGoalKind.Castability, AgentGoalUnit.PercentagePoints, AgentGoalDirection.Decrease, null, 40, null)]
    [InlineData(AgentGoalKind.Castability, AgentGoalUnit.PercentagePoints, AgentGoalDirection.Maintain, null, null, null)]
    [InlineData(AgentGoalKind.RoleCount, AgentGoalUnit.Count, AgentGoalDirection.Increase, 1, null, "draw")]
    [InlineData(AgentGoalKind.Bracket, AgentGoalUnit.Count, AgentGoalDirection.Increase, 2, null, null)]
    [InlineData(AgentGoalKind.DeckCount, AgentGoalUnit.Count, AgentGoalDirection.Increase, null, null, null)]
    [InlineData(AgentGoalKind.RequiredPackage, AgentGoalUnit.None, AgentGoalDirection.Increase, null, null, null)]
    [InlineData(AgentGoalKind.StrategicAssessment, AgentGoalUnit.None, AgentGoalDirection.Increase, null, null, null)]
    public async Task Init_BuildWithSupportedGoal_StoresRun(
        AgentGoalKind kind, AgentGoalUnit unit, AgentGoalDirection direction, int? floor, int? ceiling, string? subject)
    {
        var goal = new AgentGoal
        {
            Kind = kind,
            Unit = unit,
            Subject = subject,
            Direction = direction,
            Floor = floor,
            Ceiling = ceiling
        };
        using var run = BuildFixture(goals: [goal]);

        await run.InitAsync();

        Assert.Equal(goal, Assert.Single(run.State.RunSpec.Goals));
    }

    [Fact]
    public async Task Init_TuneWithUnboundedIncreaseGoal_StoresRun()
    {
        var goal = new AgentGoal
        {
            Kind = AgentGoalKind.Castability,
            Unit = AgentGoalUnit.PercentagePoints,
            Direction = AgentGoalDirection.Increase
        };
        using var run = new Fixture(complete: true, goals: [goal]);

        await run.InitAsync();

        Assert.Equal(goal, Assert.Single(run.State.RunSpec.Goals));
    }

    [Theory]
    [InlineData(2, "NoEligibleRevision", AgentCommandExitCodes.Rejected, AgentEvaluationStoppingReason.Blocked)]
    [InlineData(1, "BudgetExhausted", AgentCommandExitCodes.Exhausted, AgentEvaluationStoppingReason.Exhausted)]
    public async Task Finish_IncompleteBuild_ReturnsSavedDraftAndCounts(
        int proposals, string error, int exitCode, AgentEvaluationStoppingReason stoppingReason)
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
        Assert.Equal(stoppingReason.ToString(), Text(outcome, "stoppingReason"));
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

    [Theory]
    [InlineData(AgentQualitativeAssessment.Favorable, true, AgentEvaluationStoppingReason.Satisfied)]
    [InlineData(AgentQualitativeAssessment.Neutral, false, AgentEvaluationStoppingReason.NoImprovementAmongEvaluated)]
    [InlineData(AgentQualitativeAssessment.Unfavorable, false, AgentEvaluationStoppingReason.NoImprovementAmongEvaluated)]
    public async Task Finish_BuildWithUpdatedStrategicJudgment_ReportsAppliedDeckEvaluation(
        AgentQualitativeAssessment assessment, bool satisfied, AgentEvaluationStoppingReason stoppingReason)
    {
        using var run = StrategicBuildFixture();
        await run.InitAsync();
        var applied = await ApplyCompletedStrategicBuildAsync(run);
        var later = await PreviewStrategicBuildAsync(run, applied, [Card(Cut)], [Card(Land)], assessment);
        Assert.Equal(nameof(AgentEvaluationDecision.Accepted), Text(later.GetProperty("data").GetProperty("evaluation"), "decision"));

        var result = await run.InvokeAsync("", "finish", run.RunId);

        if (satisfied)
        {
            AssertOk(result, "finish");
        }
        else
        {
            AssertError(result, "finish", "NoEligibleRevision", AgentCommandExitCodes.Rejected);
        }

        var outcome = result.Json.GetProperty("data").GetProperty("outcome");
        Assert.Equal(applied, outcome.GetProperty("selectedRevisionId").GetGuid());
        Assert.Equal(satisfied, outcome.GetProperty("isFinalized").GetBoolean());
        Assert.Equal(stoppingReason.ToString(), Text(outcome, "stoppingReason"));
    }

    [Fact]
    public async Task Finish_BuildWithChangedGameChangerCatalog_ReportsBlocked()
    {
        var outcome = await FinishBuildWithChangedGameChangerCatalogAsync(complete: true);

        Assert.Single(outcome.GetProperty("uncertainties").EnumerateArray(),
            uncertainty => uncertainty.GetString()!.Contains("Game Changer catalog digest changed.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Finish_IncompleteBuildWithChangedGameChangerCatalog_ReportsCatalogUncertainty()
    {
        var outcome = await FinishBuildWithChangedGameChangerCatalogAsync(complete: false);

        Assert.Contains(outcome.GetProperty("uncertainties").EnumerateArray(),
            uncertainty => uncertainty.GetString()!.Contains("Game Changer catalog digest changed.", StringComparison.Ordinal));
    }

    private static async Task<JsonElement> FinishBuildWithChangedGameChangerCatalogAsync(bool complete)
    {
        using var run = BuildFixture();
        await run.InitAsync();

        // Seed and apply against an earlier catalog. The CLI reads the current embedded catalog at finish.
        var previousCatalog = AgentGameChangerList.TryCreate(new DateOnly(2026, 1, 1), ["Fixture Commander"])!;
        var store = new AgentRunStore(run.Root, new Probe(), run.Clock, readGameChangerList: () => previousCatalog);
        var template = run.State;
        var initial = Require(store.ReadRevision(run.RunId, run.InitialId));
        var blobs = template.BlobHashes.Except(template.RevisionHashes.Values, StringComparer.Ordinal).Select(hash =>
        {
            var blob = store.ReadBlob(run.RunId, hash);
            Assert.Null(blob.Error);
            return blob.Value;
        }).ToArray();
        var runId = Guid.NewGuid();
        var spec = template.RunSpec with
        {
            RunId = runId,
            Authorization = template.RunSpec.Authorization with { RunFamilyId = runId },
            Constraints = template.RunSpec.Constraints with { GameChangerCap = 1 },
            ToolSettings = template.RunSpec.ToolSettings with
            {
                GameChangerCatalogSha256 = previousCatalog.Sha256,
                GameChangerCatalogEffectiveDate = AgentGameChangerCap.FormatDate(previousCatalog.EffectiveDate)
            }
        };
        var state = Require(store.Create(spec, initial, blobs));
        var id = runId.ToString("D");
        var catalog = AgentCommandSession.ReadCatalog(store, state);
        var workflow = new AgentRevisionWorkflow(store,
            new AgentDeckValidator(catalog, catalog, () => previousCatalog), catalog.Names);
        // Why: One preview leaves a draft; four previews fill the deck.
        int[] quantities = complete ? [25, 25, 25, 24] : [25];
        foreach (var quantity in quantities)
        {
            var preview = Require(workflow.Preview(id, new AgentRevisionChangeSet
            {
                BaseRevisionId = state.CurrentRevisionId,
                Adds = [Card(Land, quantity)]
            }));
            state = Require(workflow.Apply(id, preview.Id));
        }

        // Why: The completed deck was eligible against the catalog used to apply it.
        if (complete)
        {
            var applied = Require(store.ReadRevision(id, state.CurrentRevisionId));
            Assert.Equal(AgentRevisionEligibilityStatus.Eligible, workflow.AssessEligibility(state, applied, evidence: null).Status);
        }

        var result = await run.InvokeAsync("", "finish", id);

        AssertError(result, "finish", nameof(AgentErrorCode.GameChangerCapUnknown), AgentCommandExitCodes.Rejected);
        Assert.Contains("Game Changer catalog digest changed.", Text(result.Json.GetProperty("error"), "message"));
        var outcome = result.Json.GetProperty("data").GetProperty("outcome");
        Assert.False(outcome.GetProperty("isFinalized").GetBoolean());
        Assert.Equal(nameof(AgentEvaluationStoppingReason.Blocked), Text(outcome, "stoppingReason"));
        return outcome;
    }

    [Fact]
    public async Task Finish_CompleteIneligibleBuildWithExhaustedBudget_ReportsExhausted()
    {
        using var run = StrategicBuildFixture(proposals: 2);
        await run.InitAsync();
        var applied = await ApplyCompletedStrategicBuildAsync(run);
        var later = await PreviewStrategicBuildAsync(run, applied, [Card(Cut)], [Card(Land)],
            AgentQualitativeAssessment.Neutral);
        Assert.Equal(nameof(AgentEvaluationDecision.Accepted), Text(later.GetProperty("data").GetProperty("evaluation"), "decision"));

        var result = await run.InvokeAsync("", "finish", run.RunId);

        AssertError(result, "finish", "BudgetExhausted", AgentCommandExitCodes.Exhausted);
        var message = Text(result.Json.GetProperty("error"), "message");
        Assert.StartsWith("BudgetExhausted", message);
        Assert.Contains("Strategic goal 0 requires a Favorable assessment.", message);
        var outcome = result.Json.GetProperty("data").GetProperty("outcome");
        Assert.Equal(applied, outcome.GetProperty("selectedRevisionId").GetGuid());
        Assert.False(outcome.GetProperty("isFinalized").GetBoolean());
        Assert.Equal(nameof(AgentEvaluationStoppingReason.Exhausted), Text(outcome, "stoppingReason"));
    }

    [Fact]
    public async Task Rollback_BuildToCompleteAncestorWithUnfavorableStrategy_RejectsModel()
    {
        using var run = StrategicBuildFixture();
        await run.InitAsync();
        var ancestor = await ApplyCompletedStrategicBuildAsync(run);
        var later = await PreviewStrategicBuildAsync(run, ancestor, [Card(Cut)], [Card(Land)],
            AgentQualitativeAssessment.Unfavorable);
        var applied = AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(later, "previewId")), "apply");
        var current = applied.GetProperty("revisionId").GetGuid();

        var result = await run.InvokeAsync("", "rollback", run.RunId, current.ToString("D"), ancestor.ToString("D"));

        AssertError(result, "rollback", "RevisionRejected", AgentCommandExitCodes.Rejected);
        Assert.Equal(current, run.State.CurrentRevisionId);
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

    [Theory]
    [InlineData(true, false, AgentEvidenceStatus.Available, AgentEvidenceCompleteness.Complete)]
    [InlineData(true, true, AgentEvidenceStatus.Partial, AgentEvidenceCompleteness.Partial)]
    [InlineData(false, false, AgentEvidenceStatus.NoData, AgentEvidenceCompleteness.Complete)]
    [InlineData(false, true, AgentEvidenceStatus.Partial, AgentEvidenceCompleteness.Partial)]
    public async Task Discover_BuildRun_FiltersBeforeClassifyingEvidence(bool hasApprovedHit, bool truncated,
        AgentEvidenceStatus status, AgentEvidenceCompleteness completeness)
    {
        using var transport = DiscoverTransport(truncated);
        using var run = DiscoverRun(transport, AgentMode.Build, hasApprovedHit);
        await run.InitAsync();

        var command = await run.InvokeAsync("", DiscoverArgs(run, useObserve: true, "draw"));
        var evidence = AssertOk(command, "observe").GetProperty("data");
        var result = evidence.GetProperty("result");

        Assert.Equal(status.ToString(), Text(evidence, "status"));
        Assert.Equal(completeness.ToString(), Text(evidence, "completeness"));
        Assert.Equal(truncated, result.GetProperty("searchTruncated").GetBoolean());
        Assert.Equal(truncated, evidence.GetProperty("truncated").GetBoolean());
        Assert.Equal(hasApprovedHit ? new[] { "FIXTURE MAYBE" } : Array.Empty<string>(),
            result.GetProperty("candidates").EnumerateArray().Select(card => Text(card, "name")));
        Assert.Equal(hasApprovedHit ? 1 : 2, result.GetProperty("excludedCounts").GetProperty("outside-approved-pool").GetInt32());
        Assert.Equal(2, result.GetProperty("scannedCount").GetInt32());
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        AssertDiscoverRequests(transport);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discover_BuildRunWithLocalSource_ReturnsOnlyApprovedCandidates(bool useObserve)
    {
        var approved = new DiscoveryCandidateData("Fixture Cut", null, null, 2, "Instant", null, ["U"],
            "legal", ["draw"], ["classifier:draw"], 0, 0, []);
        var outside = approved with { Name = "Fixture Outside" };
        var discovery = new DiscoverData(["Fixture Commander"], ["U"], "draw", "fixture-query",
            [approved, outside], 2, new Dictionary<string, int>(), false);
        using var run = new Fixture(deckTools: new DeckToolFakes(discovery: discovery),
            providers: [new AgentProviderPermission
            {
                Provider = AgentProvider.Scryfall,
                AllowedData = [AgentProviderData.CommanderName]
            }],
            configureSpec: spec => spec with
            {
                Mode = AgentMode.Build,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = [Card(Land, 99), Card(Cut)],
                InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)]
            });
        await run.InitAsync();

        var command = await run.InvokeAsync("", DiscoverArgs(run, useObserve, "draw"));
        var result = AssertOk(command, useObserve ? "observe" : "discover").GetProperty("data").GetProperty("result");
        var candidates = result.GetProperty("candidates").EnumerateArray().Select(card => Text(card, "name")).ToArray();

        Assert.Equal(new[] { approved.Name }, candidates);
        Assert.DoesNotContain(outside.Name, candidates);
    }

    [Theory]
    [InlineData(false, "draw", AgentErrorCode.UnsupportedProvider)]
    [InlineData(true, "unknown-role", AgentErrorCode.InvalidRunInput)]
    public async Task Discover_BuildRun_RequiresAuthorizedProviderAndValidRole(bool authorized, string role, AgentErrorCode error)
    {
        using var transport = DiscoverTransport();
        using var run = DiscoverRun(transport, AgentMode.Build, authorized: authorized);
        await run.InitAsync();

        AssertError(await run.InvokeAsync("", DiscoverArgs(run, useObserve: true, role)), "observe",
            error.ToString(), AgentCommandExitCodes.Rejected);
        Assert.Empty(transport.Requests);
        Assert.Empty(run.State.Reservations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discover_BuildAndTune_KeepSeparateEvidenceForTheSameRequest(bool buildFirst)
    {
        using var buildTransport = DiscoverTransport();
        using var tuneTransport = DiscoverTransport();
        using var build = DiscoverRun(buildTransport, AgentMode.Build);
        using var tune = DiscoverRun(tuneTransport, AgentMode.Tune);
        await build.InitAsync();
        await tune.InitAsync();
        var request = new CardDiscoveryRequest { CommanderNames = ["Fixture Commander"], RoleKey = "draw" };
        async Task<AgentEvidence<ObservedDiscovery>> ObserveAsync(Fixture run) =>
            Require(await run.Observe(run.Store, run.RunId, run.Root).ObserveDiscoverAsync(AgentKnowledgeSource.Prod, request));

        var first = await ObserveAsync(buildFirst ? build : tune);
        var second = await ObserveAsync(buildFirst ? tune : build);
        var buildEvidence = buildFirst ? first : second;
        var tuneEvidence = buildFirst ? second : first;

        Assert.Null(first.ReusedEvidenceId);
        Assert.Null(second.ReusedEvidenceId);
        Assert.Equal(tuneEvidence.ParameterHash, buildEvidence.ParameterHash);
        Assert.Equal("build-approved-pool-discover-v1", buildEvidence.Fingerprint.LocalVersion);
        Assert.Null(tuneEvidence.Fingerprint.LocalVersion);
        Assert.Equal("FIXTURE MAYBE", Assert.Single(buildEvidence.Result!.Candidates).Name);
        Assert.Equal(new[] { "FIXTURE MAYBE", "Fixture Outside" },
            tuneEvidence.Result!.Candidates.Select(card => card.Name).Order(StringComparer.Ordinal));
        Assert.False(tuneEvidence.Result.ExcludedCounts.ContainsKey("outside-approved-pool"));

        Assert.Equal(buildEvidence.EvidenceId, (await ObserveAsync(build)).ReusedEvidenceId);
        Assert.Equal(tuneEvidence.EvidenceId, (await ObserveAsync(tune)).ReusedEvidenceId);
        AssertDiscoverRequests(buildTransport);
        AssertDiscoverRequests(tuneTransport);
        Assert.Equal(2, build.State.GetChargedCost().Observations);
        Assert.Equal(2, tune.State.GetChargedCost().Observations);
    }

    private static Fixture DiscoverRun(CandidateTransport transport, AgentMode mode, bool hasApprovedHit = true,
        bool authorized = true) =>
        CandidateRun(transport, authorized: false,
            knowledgeSource: AgentProvider.ProductionCategories,
            pool: mode == AgentMode.Build ? AgentPoolMode.ApprovedList : AgentPoolMode.AllLegal,
            scryfallData: authorized ? [AgentProviderData.CommanderName] : null,
            configure: spec =>
            {
                spec = spec with
                {
                    Providers = [.. spec.Providers, new AgentProviderPermission
                    {
                        Provider = AgentProvider.ProductionCategories,
                        AllowedData = [AgentProviderData.CommanderName]
                    }]
                };
                return mode == AgentMode.Build
                    ? spec with
                    {
                        Mode = AgentMode.Build,
                        ApprovedPool = hasApprovedHit ? [Card(Land, 99), Card(BoardCard)] : [Card(Land, 99)],
                        InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
                        CandidateBoards = []
                    }
                    : spec;
            });

    private const string CandidateCategoryHost = "fixture-categories.example";

    private static void AssertDiscoverRequests(CandidateTransport transport) =>
        Assert.Equal(new[] { "api.scryfall.com", "api.scryfall.com", CandidateCategoryHost },
            transport.Requests.Select(uri => uri.Host));

    private static CandidateTransport DiscoverTransport(bool truncated = false) =>
        new((uri, _) =>
        {
            if (uri.Host == CandidateCategoryHost)
            {
                Assert.Equal($"/{CategoryKnowledgeApiRoutes.Prefix}/{CategoryKnowledgeApiRoutes.CommanderRows}", uri.AbsolutePath);
                return Response(JsonSerializer.Serialize(new { rows = Array.Empty<object>(), truncated = false }));
            }

            Assert.Equal("api.scryfall.com", uri.Host);
            Assert.Equal("/cards/search", uri.AbsolutePath);
            if (uri.Query.Contains("order=name", StringComparison.Ordinal))
            {
                return Response(JsonSerializer.Serialize(new
                {
                    data = new[] { new { name = "Fixture Commander", color_identity = new[] { "U" } } }
                }));
            }

            Assert.Contains("order=edhrec", uri.Query);
            Assert.DoesNotContain("page=2", uri.Query);
            return Response(JsonSerializer.Serialize(new
            {
                data = new[] { "FIXTURE MAYBE", "Fixture Outside" }.Select(name => new
                {
                    name,
                    type_line = "Instant",
                    oracle_text = "Draw two cards.",
                    mana_cost = "{1}{U}",
                    cmc = 2,
                    color_identity = new[] { "U" },
                    legalities = new { commander = "legal" }
                }),
                has_more = truncated,
                next_page = truncated ? "https://api.scryfall.com/cards/search?order=edhrec&page=2" : null
            }));
        });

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

    private static Fixture BuildFixture(int proposals = 10, IReadOnlyList<AgentGoal>? goals = null) =>
        new(proposals: proposals, goals: goals, configureSpec: spec => spec with
        {
            Mode = AgentMode.Build,
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Card(Land, 99)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)]
        });

    private static Fixture StrategicBuildFixture(int proposals = 10) =>
        new(proposals: proposals, goals: [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }], configureSpec: spec => spec with
        {
            Mode = AgentMode.Build,
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Card(Land, 99), Card(Cut)],
            InitialDeck = [Card(Commander, zone: AgentZone.CommandZone), Card(Land, 75)],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 }
        });

    private static async Task<Guid> ApplyCompletedStrategicBuildAsync(Fixture run)
    {
        var preview = await PreviewStrategicBuildAsync(run, run.InitialId, [Card(Land, 24)], [],
            AgentQualitativeAssessment.Neutral);
        var applied = AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        return applied.GetProperty("revisionId").GetGuid();
    }

    private static async Task<JsonElement> PreviewStrategicBuildAsync(Fixture run, Guid basis,
        IReadOnlyList<AgentCardQuantity> adds, IReadOnlyList<AgentCardQuantity> removes, AgentQualitativeAssessment baseline)
    {
        var change = JsonSerializer.Serialize(new
        {
            BaseRevisionId = basis,
            Adds = adds,
            Removes = removes,
            StrategicAssessments = new[]
            {
                new AgentPreviewStrategicAssessment
                {
                    GoalIndex = 0,
                    Baseline = new AgentStrategicJudgment { Assessment = baseline, Reason = "Commander support in the applied deck." },
                    Candidate = new AgentStrategicJudgment
                    {
                        Assessment = AgentQualitativeAssessment.Favorable,
                        Reason = "The proposed deck supports its commander."
                    }
                }
            }
        }, AgentCommandJson.Output);
        return AssertOk(await run.InvokeAsync(change, "preview", run.RunId), "preview");
    }

    private static async Task<Guid> ApplyBuildBatchAsync(Fixture run, Guid basis, int quantity)
    {
        var preview = AssertOk(await run.InvokeAsync(Change(basis, adds: [Card(Land, quantity)]), "preview", run.RunId),
            "preview");
        var applied = AssertOk(await run.InvokeAsync("", "apply", run.RunId, Text(preview, "previewId")), "apply");
        return applied.GetProperty("revisionId").GetGuid();
    }
}
