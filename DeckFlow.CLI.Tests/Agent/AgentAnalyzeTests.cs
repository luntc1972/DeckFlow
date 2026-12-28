using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentAnalyzeWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies analyze initialization, proposal lineage, and store operation guards.</summary>
public sealed class AgentAnalyzeTests
{
    /// <summary>Analyze initialization accepts an incomplete initial deck.</summary>
    [Fact]
    public void Init_AnalyzeMode_NoFinalCountRequired()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(99)));

        Assert.Equal(AgentMode.Analyze, run.State.RunSpec.Mode);
        Assert.Equal(99, run.Initial.Entries.Sum(entry => entry.Quantity));
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
    }

    /// <summary>Analyze shares Tune's defaults and commander checks and requires a bounded depth seal.</summary>
    [Fact]
    public void Init_AnalyzeMode_TuneBatchDefaultsAndCommanderChecks()
    {
        var request = Request(AgentMode.Analyze, Deck(100)) with { BatchLimits = null };
        var tune = Request(AgentMode.Tune, request.InitialDeck) with { BatchLimits = null };
        var spec = Assert.IsType<AgentRunSpec>(Initialize(request).Spec);
        Assert.Equal(5, spec.Authorization.BatchLimits.Adds);
        Assert.Equal(5, spec.Authorization.BatchLimits.Removes);
        Assert.Equal(Assert.IsType<AgentRunSpec>(Initialize(tune).Spec).Authorization.BatchLimits,
            spec.Authorization.BatchLimits);

        var misplaced = new[] { Card(AgentWorkflowFixture.Commander), Card(Island, 99) };
        var tuneError = Initialize(tune with { InitialDeck = misplaced }).Error;
        Assert.Equal(AgentErrorCode.InvalidRunInput, tuneError);
        Assert.Equal(tuneError, Initialize(request with { InitialDeck = misplaced }).Error);

        Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(request with { ToolSettings = new AgentToolSettings() }).Error);
        foreach (var invalid in new[] { 0, 17 })
        {
            Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(WithDepth(request, invalid)).Error);
        }
        foreach (var valid in new[] { 1, 16 })
        {
            Assert.Null(Initialize(WithDepth(request, valid)).Error);
        }
        Assert.Equal(AgentErrorCode.InvalidRunInput, Initialize(WithDepth(tune, 1)).Error);
    }

    /// <summary>Analyze rejects revision mutation and finalization before reserving or charging.</summary>
    [Fact]
    public void Analyze_StoreApplyAndFinish_Reject()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var preview = run.Preview([Card(Id(1))], [Card(Island)]);
        var initialId = run.Initial.RevisionId;
        var candidate = preview.Candidate.Revision;
        var before = run.State;

        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Apply(run.RunId, initialId, candidate).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Finish(run.RunId, candidate.RevisionId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Store.Rollback(run.RunId, initialId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Workflow.Apply(run.RunId, preview.Id).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable, run.Workflow.Finish(run.RunId).Error);
        Assert.Equal(AgentErrorCode.AnalyzeOperationUnavailable,
            run.Store.RestoreAncestor(run.RunId, initialId, initialId, userAuthorized: false,
                (_, _, _, _) => throw new InvalidOperationException("Analyze rollback must reject before assessment.")).Error);

        var after = run.State;
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
        Assert.Equal(before.Reservations.ToArray(), after.Reservations.ToArray());
        Assert.Equal(initialId, after.CurrentRevisionId);
        Assert.Null(after.Finalization);
    }

    /// <summary>A chained proposal still permits its first rejection.</summary>
    [Fact]
    public void Analyze_RejectProposalOnOtherVersion_RecordsReject()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var first = run.Preview([Card(Id(1))], [Card(Island)]);
        var second = Value(run.ProposeFrom(first.Candidate.Revision.RevisionId, [Card(Id(2))], [Card(Island)]));
        Assert.NotEqual(run.State.CurrentRevisionId, second.Changes.BaseRevisionId);
        var rejected = Value(run.Workflow.Reject(run.RunId, second.Id, "Keep the first version."));
        Assert.Equal(second.Candidate.Revision.RevisionId, Assert.Single(rejected.Decisions).RevisionId);
        Assert.Equal(AgentOperation.Reject, rejected.Decisions[0].Operation);
    }

    /// <summary>Analyze proposals also accept only one decision.</summary>
    [Fact]
    public void Analyze_SecondReject_RefusesWithoutDecision()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var preview = run.Preview([Card(Id(1))], [Card(Island)]);
        Value(run.Workflow.Reject(run.RunId, preview.Id, "First reason."));
        var before = File.ReadAllBytes(run.StatePath);
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, run.Workflow.Reject(run.RunId, preview.Id, "Second reason.").Error);
        Assert.Equal(before, File.ReadAllBytes(run.StatePath));
        Assert.Equal("First reason.", Assert.Single(run.State.Decisions).Rationale);
    }

    /// <summary>Analyze records a candidate's parent and depth when the base is already a preview.</summary>
    [Fact]
    public void Analyze_PreviewFromPreview_RecordsLineage()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var second = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision;

        var versions = run.State.AnalyzeVersions;
        Assert.Equal(run.Initial.RevisionId, versions[firstId].ParentVersionId);
        Assert.Equal(1, versions[firstId].Depth);
        Assert.Equal(firstId, versions[second.RevisionId].ParentVersionId);
        Assert.Equal(2, versions[second.RevisionId].Depth);
        Assert.Contains(second.Entries, entry => entry.CardId == Id(1));
        Assert.Equal(AgentErrorCode.RevisionNotFound, run.ProposeFrom(Id(999), [Card(Id(3))], [Card(Island)]).Error);
    }

    /// <summary>A completed analyze proposal is a readable snapshot without advancing the current revision.</summary>
    [Fact]
    public void Analyze_ProposalCompletion_IndexesSnapshotKeepsCurrent()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var candidate = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision;

        var state = run.State;
        var version = Assert.Single(state.AnalyzeVersions).Value;
        Assert.Equal(candidate.RevisionId, version.VersionId);
        Assert.Equal(AgentAnalyzeVersionSource.Preview, version.Source);
        Assert.Equal(state.RevisionHashes[candidate.RevisionId], version.BlobHash);
        var stored = Value(run.Store.ReadRevision(run.RunId, candidate.RevisionId));
        Assert.Equal(candidate.RevisionId, stored.RevisionId);
        Assert.Equal(candidate.BaseRevisionId, stored.BaseRevisionId);
        Assert.Equal(candidate.DeckHash, stored.DeckHash);
        Assert.Equal(candidate.Entries.ToArray(), stored.Entries.ToArray());
        Assert.Equal(run.Initial.RevisionId, state.CurrentRevisionId);
        Assert.Equal(AgentReservationStatus.Succeeded, Assert.Single(state.Reservations).Status);
    }

    /// <summary>Reopened runs retain the lineage and can derive another version from it.</summary>
    [Fact]
    public void Analyze_Lineage_SurvivesReopen()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var secondId = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision.RevisionId;
        var before = run.State.AnalyzeVersions.OrderBy(pair => pair.Key).ToArray();

        run.Reopen();

        Assert.Equal(before, run.State.AnalyzeVersions.OrderBy(pair => pair.Key).ToArray());
        var thirdId = Value(run.ProposeFrom(secondId, [Card(Id(3))], [Card(Island)])).Candidate.Revision.RevisionId;
        var third = run.State.AnalyzeVersions[thirdId];
        Assert.Equal(secondId, third.ParentVersionId);
        Assert.Equal(3, third.Depth);
    }

    /// <summary>Depth failures charge the proposal and a persisted parent cycle prevents reopen.</summary>
    [Fact]
    public void Analyze_LineageCycleOrDepthCap_Rejects()
    {
        using var run = new AgentWorkflowFixture(WithDepth(Request(AgentMode.Analyze, Deck(100)), 2));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var secondId = Value(run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)])).Candidate.Revision.RevisionId;
        var before = run.State;

        Assert.Equal(AgentErrorCode.LineageDepthExceeded, run.ProposeFrom(secondId, [Card(Id(3))], [Card(Island)]).Error);
        var after = run.State;
        Assert.Equal(before.GetChargedCost().Proposals + 1, after.GetChargedCost().Proposals);
        Assert.Equal(AgentReservationStatus.Failed, after.Reservations[^1].Status);
        Assert.Equal(before.RevisionHashes.Count, after.RevisionHashes.Count);
        Assert.Equal(before.AnalyzeVersions.Count, after.AnalyzeVersions.Count);
        Assert.Equal(before.RevisionPreviews.Count, after.RevisionPreviews.Count);

        WriteParentCycle(run.StatePath, run.Initial.RevisionId, secondId);
        run.Reopen();
        var reopened = run.Store.Open(run.RunId);
        Assert.Null(reopened.Value);
        Assert.True(reopened.Error is AgentErrorCode.StateCorrupt or AgentErrorCode.LineageCycle);
    }

    /// <summary>Tune rejects a proposal based on an unapplied preview and does not index its snapshot.</summary>
    [Fact]
    public void Tune_PreviewFromPreview_Rejects()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100)));
        var firstId = run.Preview([Card(Id(1))], [Card(Island)]).Candidate.Revision.RevisionId;
        var before = run.State;

        Assert.Equal(AgentErrorCode.StaleRevision, run.ProposeFrom(firstId, [Card(Id(2))], [Card(Island)]).Error);

        var after = run.State;
        Assert.Empty(after.AnalyzeVersions);
        Assert.Equal(run.Initial.RevisionId, Assert.Single(after.RevisionHashes).Key);
        Assert.Single(after.RevisionPreviews);
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
    }

    /// <summary>Rejects an otherwise resolved deck when its commander set differs from the run.</summary>
    [Fact]
    public async Task Analyze_ImportedVersion_DifferentCommander_Blocks()
    {
        using var fixture = new AgentAnalyzeCommandFixture();
        var input = AgentAnalyzeCommandFixture.DeckJson(commander: AgentAnalyzeCommandFixture.OtherCommanderName);

        var (code, output) = await fixture.ImportAsync(input, fixture.Authorize(input));

        Assert.Equal(AgentCommandExitCodes.Rejected, code);
        Assert.Equal("ImportCommanderMismatch", output.GetProperty("error").GetProperty("code").GetString());
        Assert.DoesNotContain(AgentAnalyzeCommandFixture.OtherCommanderName, output.GetRawText());
        Assert.Empty(fixture.State.AnalyzeVersions);

        const string comment = "Sol Ring // private import comment";
        var unresolved = AgentAnalyzeCommandFixture.DeckJson(card: comment);
        var (unresolvedCode, unresolvedOutput) = await fixture.ImportAsync(unresolved, fixture.Authorize(unresolved));

        Assert.Equal(AgentCommandExitCodes.Rejected, unresolvedCode);
        Assert.Equal("UnresolvedImportName", unresolvedOutput.GetProperty("error").GetProperty("code").GetString());
        Assert.DoesNotContain(comment, unresolvedOutput.GetRawText());
        Assert.Empty(fixture.State.AnalyzeVersions);
    }

    /// <summary>Requires an authorization file that matches the run and exact input content before charging.</summary>
    [Fact]
    public async Task Analyze_ImportWithoutUserAuthorization_Rejects()
    {
        using var fixture = new AgentAnalyzeCommandFixture();
        var input = AgentAnalyzeCommandFixture.DeckJson();
        var missingFile = fixture.WriteFile("missing-authorization.json", "{}");
        File.Delete(missingFile);

        AssertRejected(await fixture.ImportAsync(input));
        AssertRejected(await fixture.ImportAsync(input, missingFile));
        AssertRejected(await fixture.ImportAsync(input, fixture.Authorize(input + "\n")));
        AssertRejected(await fixture.ImportAsync(input, fixture.Authorize(input, runId: Guid.NewGuid())));

        void AssertRejected((int Code, JsonElement Output) result)
        {
            Assert.Equal(AgentCommandExitCodes.Rejected, result.Code);
            Assert.Equal("ImportNotAuthorized", result.Output.GetProperty("error").GetProperty("code").GetString());
            var state = fixture.State;
            Assert.Empty(state.Reservations);
            Assert.Empty(state.AnalyzeVersions);
            Assert.Single(state.RevisionHashes);
        }
    }

    [Fact]
    public async Task Import_SupervisedWithValidAuthorization_RejectsWithoutCharge()
    {
        using var fixture = new AgentAnalyzeCommandFixture { Supervised = true };
        var input = AgentAnalyzeCommandFixture.DeckJson();

        var result = await fixture.ImportAsync(input, fixture.Authorize(input));

        Assert.Equal(AgentCommandExitCodes.Rejected, result.Code);
        Assert.Equal(nameof(AgentErrorCode.ImportNotAuthorized), result.Output.GetProperty("error").GetProperty("code").GetString());
        var state = fixture.State;
        Assert.Empty(state.Reservations);
        Assert.Empty(state.AnalyzeVersions);
        Assert.Single(state.RevisionHashes);
    }

    /// <summary>Rejects import paths as untyped input even when the target contains authorized deck JSON.</summary>
    [Fact]
    public async Task Analyze_ImportArbitraryPath_Rejects()
    {
        using var fixture = new AgentAnalyzeCommandFixture();
        var valid = AgentAnalyzeCommandFixture.DeckJson();
        var path = fixture.WriteFile("private-deck.json", valid);
        var typedWithPath = valid[..^1] + ",\"path\":" + JsonSerializer.Serialize(path) + "}";
        var authorization = fixture.Authorize(valid);

        foreach (var input in new[] { typedWithPath, path })
        {
            var (code, output) = await fixture.ImportAsync(input, authorization);
            Assert.Equal(AgentCommandExitCodes.Rejected, code);
            Assert.Equal("InvalidRunInput", output.GetProperty("error").GetProperty("code").GetString());
            Assert.DoesNotContain("private-deck.json", output.GetRawText());
            Assert.Empty(fixture.State.Reservations);
            Assert.Empty(fixture.State.AnalyzeVersions);
        }
    }

    /// <summary>Uses the imported snapshot for observation input and keys evidence to its revision.</summary>
    [Fact]
    public async Task Analyze_ObserveIndexedVersion_EvidenceKeyedByVersion()
    {
        using var fixture = new AgentAnalyzeCommandFixture();
        var versionId = await fixture.ImportVersionAsync();
        var afterImport = fixture.State;
        Assert.Equal(fixture.Initial.RevisionId, afterImport.CurrentRevisionId);
        Assert.Equal(fixture.Initial.RevisionId, afterImport.AnalyzeVersions[versionId].ParentVersionId);
        Assert.Equal(AgentAnalyzeVersionSource.Import, afterImport.AnalyzeVersions[versionId].Source);
        Assert.Equal(1, afterImport.AnalyzeVersions[versionId].Depth);
        Assert.Equal(1, afterImport.GetChargedCost().Proposals);
        var reservation = Assert.Single(afterImport.Reservations);
        Assert.Equal(AgentOperation.Preview, reservation.Operation);
        Assert.Equal(AgentReservationStatus.Succeeded, reservation.Status);
        Assert.Contains(fixture.ReadRevision(versionId).Entries, entry => entry.Zone == AgentZone.MainDeck && entry.CardId == Id(913));

        var (unknownCode, unknown) = await fixture.ObserveAsync(Guid.NewGuid(), "spellbook");
        Assert.Equal(AgentCommandExitCodes.Rejected, unknownCode);
        Assert.Equal("RevisionNotFound", unknown.GetProperty("error").GetProperty("code").GetString());
        Assert.Single(fixture.State.Reservations);

        var (code, output) = await fixture.ObserveAsync(versionId, "spellbook");

        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        Assert.Equal(versionId, output.GetProperty("data").GetProperty("deckRevisionId").GetGuid());
        var card = Assert.Single(fixture.SpellbookEntries, entry => entry.Board == "mainboard");
        Assert.Equal(AgentAnalyzeCommandFixture.ImportedCardName, card.Name);
        Assert.Equal(1, card.Quantity);
    }

    /// <summary>Isolates otherwise identical observations across versions and permits reuse within a version.</summary>
    [Fact]
    public async Task Analyze_EvidenceCache_IsolatedPerVersion()
    {
        using var fixture = new AgentAnalyzeCommandFixture();
        var versionId = await fixture.ImportVersionAsync();

        var initial = await Observe(fixture.Initial.RevisionId);
        var imported = await Observe(versionId);

        Assert.Equal(fixture.Initial.RevisionId, initial.GetProperty("deckRevisionId").GetGuid());
        Assert.Equal(versionId, imported.GetProperty("deckRevisionId").GetGuid());
        Assert.Equal(initial.GetProperty("parameterHash").GetString(), imported.GetProperty("parameterHash").GetString());
        Assert.NotEqual(initial.GetProperty("evidenceId").GetGuid(), imported.GetProperty("evidenceId").GetGuid());
        Assert.Equal(JsonValueKind.Null, imported.GetProperty("reusedEvidenceId").ValueKind);
        Assert.Equal(2, fixture.State.ObservationCache.Count);
        Assert.Equal(2, fixture.State.ObservationCache.Values.Distinct().Count());
        Assert.Equal(2, fixture.CategoryExecutions);

        var reused = await Observe(versionId);
        Assert.Equal(imported.GetProperty("evidenceId").GetGuid(), reused.GetProperty("reusedEvidenceId").GetGuid());
        Assert.Equal(2, fixture.CategoryExecutions);

        async Task<JsonElement> Observe(Guid revision)
        {
            var (code, output) = await fixture.ObserveAsync(revision, "commander-categories");
            Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
            return output.GetProperty("data");
        }
    }

    /// <summary>Excludes a short revision before reserving a goldfish observation.</summary>
    [Fact]
    public async Task Analyze_HardGateFailure_ReportedNotGoldfishedOrRanked()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true);
        var invalid = await run.ImportVersionAsync();
        var before = run.State.GetChargedCost();

        await AssertErrorAsync(run.ObserveAsync(invalid, "goldfish"), AgentErrorCode.RevisionRejected);
        Assert.Equal(before, run.State.GetChargedCost());
        Assert.Equal(0, run.GoldfishExecutions);

        var report = await run.CompareAsync();
        var failure = Assert.Single(report.FailingVersions);
        Assert.Equal(invalid, failure.VersionId);
        Assert.Contains(failure.Violations, gate => gate.ValidationReason == AgentDeckValidationReason.CardCount);
        Assert.Equal(run.Initial.RevisionId, Assert.Single(Assert.Single(report.Ranking).VersionIds));
        Assert.Null(Assert.Single(report.GoldfishContext, context => context.VersionId == invalid).EvidenceId);
    }

    /// <summary>Uses the final gates for both ranking and selection of previously accepted tune revisions.</summary>
    [Fact]
    public void Analyze_RankingGate_SameValidationAsFinish()
    {
        foreach (var usePackage in new[] { false, true })
        {
            var entries = Deck(100, Card(Id(1)));
            var constraints = new AgentConstraints
            {
                RequiredPackages = usePackage
                    ? [new AgentRequiredPackage { Id = "engine", Cards = [Card(Id(1))], RequiresSpellbookEvidence = true }]
                    : []
            };
            using var analyze = new AgentWorkflowFixture(Request(AgentMode.Analyze, entries) with
            {
                Goals = usePackage ? [] : [RoleGoal(floor: 4)],
                Constraints = constraints
            });
            using var tune = new AgentWorkflowFixture(Request(AgentMode.Tune, entries) with
            {
                Goals = analyze.Spec.Goals,
                Constraints = constraints
            });
            var analyzePreview = analyze.Preview([Card(Id(2))], [Card(Island)]);
            var analyzeDraft = analyzePreview.Candidate.Revision;
            var tunePreview = tune.Preview([Card(Id(2))], [Card(Island)]);
            var tuneDraft = tunePreview.Candidate.Revision;
            Assert.Equal(analyzeDraft.Entries.ToArray(), tuneDraft.Entries.ToArray());

            AgentRevisionEvidence tuneEvidence;
            if (usePackage)
            {
                var inventory = new AgentComboInventory
                {
                    MatchesDeckRevision = true,
                    SourceStatus = AgentEvidenceStatus.Partial,
                    Truncation = new SpellbookResultTruncation { IncludedTotal = 1, IncludedReturned = 0 }
                };
                Record(analyze.Store, analyze.RunId, analyzeDraft, inventory, "spellbook",
                    analyze.Spec.ToolSettings, inventory: inventory);
                tuneEvidence = new AgentRevisionEvidence
                {
                    Packages = Evidence(tuneDraft, inventory, "spellbook", tune.Spec.ToolSettings) with
                    {
                        Provider = AgentProvider.Spellbook,
                        Status = AgentEvidenceStatus.Partial,
                        Completeness = AgentEvidenceCompleteness.Partial
                    }
                };
            }
            else
            {
                analyze.Evaluate(analyzePreview, before: null, after: new AgentRevisionEvidence
                {
                    Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>
                    {
                        [0] = Evidence(analyzeDraft, new AgentGoalObservation { Value = 2 }, "role-count", analyze.Spec.ToolSettings)
                    }
                });
                tuneEvidence = tune.Measure(tuneDraft, 2);
            }

            // Stage an accepted preview to ensure Finish independently reapplies the final gates.
            Value(tune.Store.DecideRevisionPreview(tune.RunId, tunePreview.Id, (_, stored) => stored with
            {
                Candidate = stored.Candidate with { GoalEvidence = tuneEvidence.Goals, PackageEvidence = tuneEvidence.Packages },
                Evaluation = stored.Evaluation with { Decision = AgentEvaluationDecision.Accepted, Gates = [], Goals = [] }
            }));
            Assert.Equal(tuneDraft.RevisionId, tune.State.CurrentRevisionId);

            var report = Value(analyze.Workflow.CompareAnalyzeVersions(analyze.RunId));
            var rejected = Assert.Single(report.FailingVersions, failure => failure.VersionId == analyzeDraft.RevisionId);
            Assert.Empty(report.Ranking);
            var expected = usePackage
                ? Assert.Single(rejected.Unknowns, gate => gate.ValidationReason == AgentDeckValidationReason.RequiredPackage)
                : Assert.Single(rejected.Violations, gate => gate.GoalIndex == 0);
            if (!usePackage)
            {
                Assert.Contains("floor", expected.Reason, StringComparison.OrdinalIgnoreCase);
            }
            var final = tune.Workflow.Finish(tune.RunId);
            Assert.Equal(AgentErrorCode.NoEligibleRevision, final.Error);
            Assert.Equal(expected.Reason, final.Diagnostic);
        }
    }

    /// <summary>Excludes a revision when the sealed Game Changer cap cannot be verified.</summary>
    [Fact]
    public void Analyze_UnknownGameChangerCap_NotRanked()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Analyze, Deck(100)) with
        {
            Constraints = new AgentConstraints { GameChangerCap = 0 }
        });
        var missingCatalog = new AgentRevisionWorkflow(run.Store, new AgentDeckValidator(run.Catalog, run.Catalog), run.Catalog.Names);
        var report = Value(missingCatalog.CompareAnalyzeVersions(run.RunId));

        Assert.Empty(report.Ranking);
        Assert.Contains(Assert.Single(report.FailingVersions).Unknowns,
            gate => gate.ErrorCode == AgentErrorCode.GameChangerCapUnknown);
    }

    /// <summary>Goal order and ties are independent of opposing goldfish results.</summary>
    [Fact]
    public async Task Analyze_GoldfishNumbers_ContextOnlyNeverOrder()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true, goal: RoleGoal());
        var initial = run.Initial.RevisionId;
        var version = await run.ImportFullVersionAsync();
        run.RecordGoal(initial, 1);
        run.RecordGoal(version, 3);
        run.RecordGoldfish(initial, 2);
        run.RecordGoldfish(version, 0);

        var report = await run.CompareAsync();
        Assert.Equal(new[] { version, initial }, report.Ranking.Select(group => Assert.Single(group.VersionIds)).ToArray());
        var goodGoldfish = Assert.Single(report.GoldfishContext, context => context.VersionId == initial).Summary!;
        var poorGoldfish = Assert.Single(report.GoldfishContext, context => context.VersionId == version).Summary!;
        Assert.True(goodGoldfish.AssembledAndCastable.Proportion > poorGoldfish.AssembledAndCastable.Proportion);

        run.RecordGoal(version, 1);
        var tied = Assert.Single((await run.CompareAsync()).Ranking);
        Assert.Equal(AgentAnalyzeRankingRelation.Tied, tied.Relation);
        Assert.Equal(2, tied.VersionIds.Count);
    }

    [Theory]
    [InlineData(false, "Measured")]
    [InlineData(true, "ModelJudgment")]
    public async Task Compare_OrderedAnalyzeVersions_ReportsRankingBasisInJson(bool strategic, string basis)
    {
        using var run = new AgentAnalyzeCommandFixture(goal: strategic
            ? new AgentGoal { Kind = AgentGoalKind.StrategicAssessment, Priority = 1 }
            : RoleGoal());
        var initial = run.Initial.RevisionId;
        IReadOnlyList<AgentPreviewStrategicAssessment>? assessments = strategic
            ? [new AgentPreviewStrategicAssessment
            {
                GoalIndex = 0,
                Baseline = new AgentStrategicJudgment { Assessment = AgentQualitativeAssessment.Neutral, Reason = "Initial plan." },
                Candidate = new AgentStrategicJudgment { Assessment = AgentQualitativeAssessment.Favorable, Reason = "Refined plan." }
            }]
            : null;
        var preview = await AssertOkAsync(run.PreviewAsync(initial, assessments));
        var candidate = preview.GetProperty("revisionId").GetGuid();
        if (!strategic)
        {
            run.RecordGoal(initial, 1);
            run.RecordGoal(candidate, 3);
        }

        var report = await AssertOkAsync(run.CommandAsync("compare"));
        var ranking = report.GetProperty("data").GetProperty("ranking").EnumerateArray().ToArray();
        Assert.Equal(new[] { candidate, initial }, ranking.Select(group =>
            Assert.Single(group.GetProperty("versionIds").EnumerateArray()).GetGuid()).ToArray());
        Assert.All(ranking, group => Assert.Equal(basis, group.GetProperty("basis").GetString()));
    }

    /// <summary>Rejects ordering from mismatched evidence parameters or seed.</summary>
    [Fact]
    public async Task Analyze_CompareVersions_OnlyMatchedEvidence()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal());
        var initial = run.Initial.RevisionId;
        var version = await run.ImportFullVersionAsync();
        var before = run.RecordGoal(initial, 1);
        var mismatched = run.RecordGoal(version, 9, parameterHash: "different-settings");
        var report = await run.CompareAsync();
        var group = Assert.Single(report.Ranking);

        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, group.Relation);
        Assert.Contains(before, group.EvidenceIds);
        Assert.Contains(mismatched, group.EvidenceIds);
        Assert.Contains(report.Unknowns, finding => finding.ComparedToVersionId == initial
            && finding.Reason.Contains("parameters", StringComparison.Ordinal));

        var wrongSeed = run.RecordGoal(version, 9, seed: 1234);
        report = await run.CompareAsync();
        group = Assert.Single(report.Ranking);
        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, group.Relation);
        Assert.Contains(wrongSeed, group.EvidenceIds);
        Assert.DoesNotContain(mismatched, group.EvidenceIds);
        Assert.Contains(report.Unknowns, finding => finding.ComparedToVersionId == initial
            && finding.Reason.Contains("seed", StringComparison.OrdinalIgnoreCase));

        var wrongSeedAndParameters = run.RecordGoal(version, 9, seed: 1234, parameterHash: "different-settings");
        report = await run.CompareAsync();
        group = Assert.Single(report.Ranking);
        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, group.Relation);
        Assert.Contains(wrongSeedAndParameters, group.EvidenceIds);
        Assert.DoesNotContain(wrongSeed, group.EvidenceIds);
        Assert.Contains(report.Unknowns, finding => finding.ComparedToVersionId == initial
            && finding.Reason.Contains("seed", StringComparison.OrdinalIgnoreCase)
            && finding.Reason.Contains("parameters", StringComparison.Ordinal));
    }

    /// <summary>Keeps a missing comparison from forcing an order around an established tie.</summary>
    [Fact]
    public async Task Analyze_TiedOrIncomparable_NotForcedOrder()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal());
        var imported = await run.ImportFullVersionAsync();
        run.RecordGoal(run.Initial.RevisionId, 2);
        run.RecordGoal(imported, 2);
        Assert.Equal(AgentAnalyzeRankingRelation.Tied, Assert.Single((await run.CompareAsync()).Ranking).Relation);

        var preview = await AssertOkAsync(run.PreviewAsync(imported));
        var derived = preview.GetProperty("revisionId").GetGuid();
        var group = Assert.Single((await run.CompareAsync()).Ranking);
        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, group.Relation);
        Assert.Equal(3, group.VersionIds.Count);
        Assert.Contains(derived, group.VersionIds);
    }

    /// <summary>Returns matched evidence, excluded versions, lineage, and exact lists in the CLI JSON.</summary>
    [Fact]
    public async Task Analyze_CompareCommand_MatchedEvidenceReport()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal());
        var initial = run.Initial.RevisionId;
        var imported = await run.ImportFullVersionAsync();
        var failing = await run.ImportVersionAsync();
        var first = run.RecordGoal(initial, 1);
        var second = run.RecordGoal(imported, 3);

        var output = await AssertOkAsync(run.CommandAsync("compare"));
        var data = output.GetProperty("data");
        var groups = data.GetProperty("ranking");
        Assert.Equal(2, groups.GetArrayLength());
        Assert.Equal("Ordered", groups[0].GetProperty("relation").GetString());
        Assert.Equal(imported, groups[0].GetProperty("versionIds")[0].GetGuid());
        var ids = groups[0].GetProperty("evidenceIds").EnumerateArray().Select(id => id.GetGuid()).ToArray();
        Assert.Contains(first, ids);
        Assert.Contains(second, ids);
        Assert.Equal(failing, data.GetProperty("failingVersions")[0].GetProperty("versionId").GetGuid());
        var lineage = Assert.Single(data.GetProperty("lineage").EnumerateArray(),
            row => row.GetProperty("versionId").GetGuid() == imported);
        Assert.Equal(initial, lineage.GetProperty("parentVersionId").GetGuid());
        Assert.Equal("Import", lineage.GetProperty("source").GetString());
        var entry = Assert.Single(data.GetProperty("exactList").GetProperty(imported.ToString("D")).EnumerateArray(),
            card => card.GetProperty("name").GetString() == AgentAnalyzeCommandFixture.ImportedCardName);
        Assert.Equal(1, entry.GetProperty("quantity").GetInt32());
    }

    /// <summary>Charges stored versions and observations while compare leaves all counters unchanged.</summary>
    [Fact]
    public async Task Analyze_Costs_ImportPreviewGoldfishObserveCompareFree()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true);
        var imported = await run.ImportFullVersionAsync();
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
        await AssertOkAsync(run.PreviewAsync(imported));
        Assert.Equal(2, run.State.GetChargedCost().Proposals);
        await AssertOkAsync(run.ObserveAsync(imported, "goldfish"));
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        await AssertOkAsync(run.ObserveAsync(imported, "commander-categories"));
        var charged = run.State.GetChargedCost();
        Assert.Equal(2, charged.Observations);
        Assert.Equal(0, charged.AcceptedRevisions);

        var reservations = run.State.Reservations.Count;
        await AssertOkAsync(run.CommandAsync("compare"));
        Assert.Equal(charged, run.State.GetChargedCost());
        Assert.Equal(reservations, run.State.Reservations.Count);
        Assert.Equal(1, run.GoldfishExecutions);
        Assert.Equal(1, run.CategoryExecutions);
    }

    /// <summary>Preserves read-only results after spending the proposal budget.</summary>
    [Fact]
    public async Task Analyze_ExhaustedBudget_StatusAndStoredCompareOnly()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true, proposals: 2, goal: RoleGoal());
        var initialEvidence = run.RecordGoal(run.Initial.RevisionId, 1);
        var imported = await run.ImportFullVersionAsync();
        run.RecordGoal(imported, 4);
        var preview = await AssertOkAsync(run.PreviewAsync(imported));
        var previewId = preview.GetProperty("previewId").GetString()!;
        var reservations = run.State.Reservations.Count;
        var status = (await AssertOkAsync(run.CommandAsync("status"))).GetProperty("data");
        Assert.Equal(run.Initial.RevisionId, status.GetProperty("decklistRevisionId").GetGuid());
        Assert.Equal(run.Initial.Entries.Count, status.GetProperty("decklist").GetArrayLength());
        Assert.Contains(initialEvidence, (await run.CompareAsync()).Ranking.SelectMany(group => group.EvidenceIds));

        var input = run.FullDeckJson();
        await AssertErrorAsync(run.ImportAsync(input, run.Authorize(input)), AgentErrorCode.BudgetExhausted);
        var replay = await AssertOkAsync(run.PreviewAsync(imported));
        Assert.Equal(previewId, replay.GetProperty("previewId").GetString());
        await AssertErrorAsync(run.ObserveAsync(imported, "commander-categories"), AgentErrorCode.BudgetExhausted);
        await AssertErrorAsync(run.ObserveAsync(imported, "goldfish"), AgentErrorCode.BudgetExhausted);
        await AssertErrorAsync(run.CommandAsync("apply", previewId), AgentErrorCode.AnalyzeOperationUnavailable);
        await AssertErrorAsync(run.CommandAsync("finish"), AgentErrorCode.AnalyzeOperationUnavailable);
        Assert.Equal(reservations, run.State.Reservations.Count);
        Assert.Equal(0, run.GoldfishExecutions);
        Assert.Equal(0, run.CategoryExecutions);
    }

    /// <summary>Reports Analyze as the mode of an analyze run.</summary>
    [Fact]
    public async Task Status_AnalyzeRun_ReportsAnalyzeMode()
    {
        using var run = new AgentAnalyzeCommandFixture();

        var data = (await AssertOkAsync(run.CommandAsync("status"))).GetProperty("data");

        Assert.Equal("Analyze", data.GetProperty("mode").GetString());
    }

    /// <summary>Lists every sealed goal for an analyze run.</summary>
    [Fact]
    public async Task Status_AnalyzeRun_ListsEverySealedGoalWithKind()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal());

        var data = (await AssertOkAsync(run.CommandAsync("status"))).GetProperty("data");
        var goal = Assert.Single(data.GetProperty("goals").EnumerateArray());

        Assert.Equal(0, goal.GetProperty("goalIndex").GetInt32());
        Assert.Equal(run.State.RunSpec.Goals.Single().Kind.ToString(), goal.GetProperty("kind").GetString());
    }

    /// <summary>Reports sealed goldfish settings validity for an analyze run.</summary>
    [Fact]
    public async Task Status_AnalyzeRun_ReportsGoldfishValidity()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true);
        run.ExhaustObservationBudget();

        var data = (await AssertOkAsync(run.CommandAsync("status"))).GetProperty("data");

        Assert.True(data.GetProperty("goldfish").GetProperty("isValid").GetBoolean());
    }

    /// <summary>Imports a deck version with an exhausted Observation budget.</summary>
    [Fact]
    public async Task Import_ObservationsExhausted_Succeeds()
    {
        using var run = new AgentAnalyzeCommandFixture();
        run.ExhaustObservationBudget();

        var imported = await run.ImportFullVersionAsync();

        Assert.Contains(imported, run.State.AnalyzeVersions.Keys);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    /// <summary>Completes diagnosis and ranking without a sealed simulation configuration.</summary>
    [Fact]
    public async Task Analyze_NoSealedGoldfishSettings_CompletesWithoutGoldfish()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal());
        var initialId = run.Initial.RevisionId;
        var initialEvidence = run.RecordGoal(initialId, 1);
        var imported = await run.ImportFullVersionAsync();
        run.RecordGoal(imported, 4);
        var reservations = run.State.Reservations.Count;

        var report = await run.CompareAsync();
        Assert.Contains(report.Diagnosis, finding => finding.EvidenceIds.Contains(initialEvidence));
        Assert.Equal(imported, Assert.Single(report.Ranking[0].VersionIds));
        Assert.NotNull(report.GoldfishUnavailable);
        Assert.Empty(report.GoldfishContext);
        await AssertErrorAsync(run.ObserveAsync(imported, "goldfish"), AgentErrorCode.InvalidRunInput);
        Assert.Equal(reservations, run.State.Reservations.Count);
        Assert.Equal(0, run.GoldfishExecutions);
    }

    /// <summary>Diagnoses an underperforming deck, compares its versions, and attaches simulated context.</summary>
    [Fact]
    public async Task Analyze_UnderperformingDeck_DiagnosisAndRankedVersions()
    {
        using var run = new AgentAnalyzeCommandFixture(goldfish: true, goal: RoleGoal());
        var initial = run.Initial.RevisionId;
        var underperformance = run.RecordGoal(initial, 1);
        var imported = await run.ImportFullVersionAsync();
        var derived = (await AssertOkAsync(run.PreviewAsync(imported))).GetProperty("revisionId").GetGuid();
        var invalid = await run.ImportVersionAsync();
        run.RecordGoal(imported, 3);
        var bestGoal = run.RecordGoal(derived, 5);

        await AssertOkAsync(run.ObserveAsync(initial, "goldfish"));
        await AssertOkAsync(run.ObserveAsync(imported, "goldfish"));
        await AssertOkAsync(run.ObserveAsync(derived, "goldfish"));
        await AssertErrorAsync(run.ObserveAsync(invalid, "goldfish"), AgentErrorCode.RevisionRejected);

        var report = await run.CompareAsync();
        Assert.Contains(report.Diagnosis, finding => finding.VersionId == initial && finding.EvidenceIds.Contains(underperformance));
        Assert.Equal(new[] { derived, imported, initial }, report.Ranking.Select(group => Assert.Single(group.VersionIds)).ToArray());
        Assert.Contains(bestGoal, report.Ranking[0].EvidenceIds);
        Assert.Equal(invalid, Assert.Single(report.FailingVersions).VersionId);
        Assert.Equal(imported, Assert.Single(report.Lineage, version => version.VersionId == derived).ParentVersionId);
        Assert.DoesNotContain(report.ExactList[imported], card => card.Name == "Opt");
        Assert.Contains(report.ExactList[derived], card => card.Name == "Opt" && card.Quantity == 1);
        foreach (var version in new[] { initial, imported, derived })
        {
            var goldfish = Assert.Single(report.GoldfishContext, context => context.VersionId == version);
            Assert.NotNull(goldfish.Summary);
            var goldfishId = Assert.IsType<Guid>(goldfish.EvidenceId);
            Assert.DoesNotContain(goldfishId, report.Ranking.SelectMany(group => group.EvidenceIds));
        }
        Assert.Null(report.GoldfishUnavailable);
        Assert.Equal(3, run.GoldfishExecutions);
    }

    private static AgentRunInitRequest WithDepth(AgentRunInitRequest request, int depth) => request with
    {
        ToolSettings = request.ToolSettings with
        {
            Parameters = new Dictionary<string, string> { ["analyze.maxLineageDepth"] = depth.ToString(CultureInfo.InvariantCulture) }
        }
    };

    private static void WriteParentCycle(string path, Guid initialId, Guid secondId)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var before = document.RootElement.GetProperty("payload").GetRawText();
        Assert.Equal(document.RootElement.GetProperty("sha256").GetString(),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(before))));
        var after = before.Replace($"\"parentVersionId\":\"{initialId:D}\"",
            $"\"parentVersionId\":\"{secondId:D}\"", StringComparison.Ordinal);
        Assert.NotEqual(before, after);

        // Recompute the checksum so the edited payload reaches lineage validation.
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(after)));
        File.WriteAllText(path, $"{{\"sha256\":\"{hash}\",\"payload\":{after}}}");
    }
}
