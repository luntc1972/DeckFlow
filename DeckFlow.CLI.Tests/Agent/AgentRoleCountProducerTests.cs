using DeckFlow.Core.Agent;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Services.CutLab;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises the CLI RoleCount producer using Cut Lab and an isolated transport.</summary>
public sealed class AgentRoleCountProducerTests
{
    /// <summary>Rejects either database changing while assignment is in progress.</summary>
    [Theory]
    [InlineData("category-knowledge.db")]
    [InlineData("feedback.db")]
    [InlineData("category-knowledge.db-wal")]
    [InlineData("feedback.db-wal")]
    public async Task RoleCount_LocalDbChangedMidMeasurement_Omitted(string filename)
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();
        fixture.OnCategoryRead = () => fixture.ChangeSnapshot(filename);

        var pair = await MeasurePairAsync(run, fixture);

        AssertOmitted(pair, "local knowledge changed during measurement");
        Assert.NotEmpty(fixture.Requests);
    }

    /// <summary>Measures roles without contacting Spellbook even when it is authorized.</summary>
    [Fact]
    public async Task RoleCount_NoSpellbookRequest()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();

        var pair = await MeasurePairAsync(run, fixture);

        Assert.All(pair.Values, goals => Assert.NotNull(goals[0].Evidence));
        Assert.NotEmpty(fixture.Requests);
        Assert.DoesNotContain(fixture.Requests, uri => uri.Host.Contains("spellbook", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Builds role-count evidence from pinned facts without making outbound requests.</summary>
    [Fact]
    public async Task MeasureAsync_WithPinnedRoleCountFacts_MakesNoOutboundRequests()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();
        var initial = await MeasurePairAsync(run, fixture);
        Assert.All(initial.Values, goals => Assert.NotNull(goals[0].Evidence));
        Assert.NotEmpty(fixture.Requests);

        fixture.Requests.Clear();
        var measured = await MeasurePairAsync(run, fixture);

        Assert.Equal(2, measured.Count);
        Assert.All(measured.Values, goals => Assert.NotNull(goals[0].Evidence));
        Assert.Empty(fixture.Requests);
    }

    /// <summary>Produces complete evidence with Scryfall and local categories as the only inputs.</summary>
    [Fact]
    public async Task RoleCount_SuppressedProviders_StillComplete()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();

        var pair = await MeasurePairAsync(run, fixture);

        Assert.All(pair.Values, goals => Assert.Equal(AgentEvidenceCompleteness.Complete,
            Assert.IsType<AgentEvidence<AgentGoalObservation>>(goals[0].Evidence).Completeness));
        Assert.NotEmpty(fixture.Requests);
        Assert.All(fixture.Requests, uri => Assert.Equal("api.scryfall.com", uri.Host));
        Assert.Contains(pair.Values, goals => goals[0].Evidence!.Result!.Value == 1);
    }

    /// <summary>Charges one observation and assigns each revision once for two goals.</summary>
    [Fact]
    public async Task RoleCount_TwoGoalsOneObservation()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount(), RoleCount("ramp") with { Priority = 2 }));
        using var fixture = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, fixture);

        Assert.Equal(1, run.State.GetChargedCost().Observations);
        var categoryInputs = fixture.CategoryInputs.ToArray();
        Assert.Equal(2, categoryInputs.Length);
        Assert.DoesNotContain(run.Catalog.Names[Id(4)], categoryInputs[0]);
        Assert.Contains(run.Catalog.Names[Id(4)], categoryInputs[1]);
        Assert.All(run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId].Values,
            result => Assert.NotNull(result.Evidence));
        Assert.Equal(2, run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId].Count);
    }

    /// <summary>Discards the pair when the shared cap blocks the final collection attempt.</summary>
    [Fact]
    public async Task RoleCount_BlockedProvider_FinalAttempt_OverCap()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();
        var uniqueCandidateNames = Enumerable.Range(0,
                (AgentCostTable.MaxDeckToolNestedRequests - 1) * ScryfallLimits.CollectionBatchSize + 1)
            .ToDictionary(index => Id(2000 + index), index => $"Fixture Role Card {index}");
        var names = run.Catalog.Names.Concat(uniqueCandidateNames).ToDictionary(pair => pair.Key, pair => pair.Value);
        var candidate = run.Initial with
        {
            RevisionId = Id(999),
            Entries = uniqueCandidateNames.Keys.Select(id => Card(id)).ToArray()
        };

        var pair = await fixture.Create(run.Store, names).MeasureAsync(run.State, run.Initial, candidate, [0], CancellationToken.None);

        AssertOmitted(pair, "Observation request cap exceeded.");
        Assert.Equal(AgentCostTable.MaxDeckToolNestedRequests, fixture.Requests.Count);
        Assert.All(fixture.Requests, uri => Assert.Equal("/cards/collection", uri.AbsolutePath));
    }

    /// <summary>Checks both evidence envelopes against the sealed preview evaluation request.</summary>
    [Fact]
    public async Task RoleCount_BaselineCandidate_Comparable()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, fixture);
        var before = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
            run.State.GoalMeasurements[preview.Baseline.Revision.RevisionId][0].Evidence);
        var after = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
            run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0].Evidence);
        var request = new AgentEvaluationRequest
        {
            Spec = run.Spec,
            Baseline = preview.Baseline,
            Candidate = preview.Candidate,
            EvidenceWindowStart = run.Spec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = Now,
            EvaluatedAt = Now
        };

        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, preview.Baseline.Revision, before));
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, preview.Candidate.Revision, after));
        Assert.Null(AgentEvaluationEvidence.Compare(before, after));
        Assert.Equal("sealed", before.Settings.Parameters["fixture"]);
        Assert.Equal(run.Spec.ToolSettings.Seed, before.Settings.Seed);
        Assert.Equal(Now, after.ObservedAt);
        Assert.False(string.IsNullOrWhiteSpace(before.Fingerprint.LocalContentHash));
        Assert.Equal(before.Fingerprint.LocalContentHash, after.Fingerprint.LocalContentHash);
    }

    [Fact]
    public async Task MeasureAsync_ConfiguredCategoryLookupModes_ProduceDistinctParameterHashes()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();

        var legacy = await MeasureHashAsync(CutLabCategoryLookupMode.Legacy);
        var boardRole = await MeasureHashAsync(CutLabCategoryLookupMode.BoardRole);

        Assert.NotEqual(legacy, boardRole);

        async Task<string> MeasureHashAsync(CutLabCategoryLookupMode mode)
        {
            var pair = await MeasurePairAsync(run, fixture, categoryLookupMode: mode);
            var evidence = Assert.IsType<AgentEvidence<AgentGoalObservation>>(pair[run.Initial.RevisionId][0].Evidence);
            var value = Assert.IsType<decimal>(evidence.Result?.Value);
            var expected = AgentRoleCountMeasure.CreateMeasurement(run.Spec, run.Initial, 0,
                new AgentRoleCountResult(value), evidence.Fingerprint.LocalContentHash!,
                evidence.ObservedAt, mode.ToString());
            Assert.Equal(expected.Evidence!.ParameterHash, evidence.ParameterHash);
            return evidence.ParameterHash;
        }
    }

    [Fact]
    public async Task MeasureAsync_OracleTagRolesEnabled_CountsIndexRolesAndChangesParameterHash()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount("protection")));
        using var fixture = new AgentRoleCountProducerFixture();
        var index = new OracleTagRoleIndex(OracleTagRoleIndex.CurrentFormatVersion, "", "", 1,
            new Dictionary<Guid, IReadOnlyList<string>> { [Id(4)] = ["protection"] });

        var tagged = await MeasureAsync(true, index);
        var untagged = await MeasureAsync(true, null);
        var disabled = await MeasureAsync(false, index);
        var disabledWithoutIndex = await MeasureAsync(false, null);

        Assert.Equal(1m, tagged.Result!.Value);
        Assert.Equal(0m, untagged.Result!.Value);
        Assert.NotEqual(tagged.ParameterHash, untagged.ParameterHash);
        Assert.Equal(0m, disabled.Result!.Value);
        Assert.Equal(disabledWithoutIndex.ParameterHash, disabled.ParameterHash);
        Assert.NotEqual(disabled.ParameterHash, untagged.ParameterHash);

        async Task<AgentEvidence<AgentGoalObservation>> MeasureAsync(bool enabled, OracleTagRoleIndex? roleIndex)
        {
            var settings = run.Spec.ToolSettings with
            {
                FeatureFlags = new Dictionary<string, bool> { [CutLabTagRoleMerger.OracleTagRolesFlagKey] = enabled },
            };
            var state = run.State with { RunSpec = run.Spec with { ToolSettings = settings } };
            var candidate = run.Initial with { RevisionId = Id(999), Entries = Deck(100, Card(Id(4))) };
            var producer = fixture.Create(run.Store, run.Catalog.Names, oracleTagRoles: new OracleTagProvider(roleIndex));
            var pair = await producer.MeasureAsync(state, run.Initial, candidate, [0], CancellationToken.None);
            return Assert.IsType<AgentEvidence<AgentGoalObservation>>(pair[candidate.RevisionId][0].Evidence);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MeasureAsync_UnavailableOracleTagRoleIndex_MatchesUnappliedParameterHash(bool emptyIndex)
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount("protection")));
        using var fixture = new AgentRoleCountProducerFixture();
        var settings = run.Spec.ToolSettings with
        {
            FeatureFlags = new Dictionary<string, bool> { [CutLabTagRoleMerger.OracleTagRolesFlagKey] = true },
        };
        var state = run.State with { RunSpec = run.Spec with { ToolSettings = settings } };
        var index = emptyIndex
            ? new OracleTagRoleIndex(OracleTagRoleIndex.CurrentFormatVersion, "", "", 0,
                new Dictionary<Guid, IReadOnlyList<string>>())
            : null;
        const CutLabCategoryLookupMode mode = CutLabCategoryLookupMode.Legacy;
        var withProvider = await MeasureAsync(new OracleTagProvider(index));
        var withoutProvider = await MeasureAsync(null);
        var value = Assert.IsType<decimal>(withProvider.Result?.Value);
        var unapplied = AgentRoleCountMeasure.CreateMeasurement(state.RunSpec, run.Initial, 0,
            new AgentRoleCountResult(value), withProvider.Fingerprint.LocalContentHash!,
            withProvider.ObservedAt, mode.ToString(), oracleTagRolesEnabled: true, oracleTagRolesApplied: false);

        Assert.Equal(unapplied.Evidence!.ParameterHash, withProvider.ParameterHash);
        Assert.Equal(withoutProvider.ParameterHash, withProvider.ParameterHash);

        async Task<AgentEvidence<AgentGoalObservation>> MeasureAsync(IOracleTagRoleIndexProvider? provider)
        {
            var candidate = run.Initial with { RevisionId = Id(999), Entries = Deck(100, Card(Id(4))) };
            var producer = fixture.Create(run.Store, run.Catalog.Names, mode, provider, removeBundledOracleTagRoleIndexProvider: true);
            var pair = await producer.MeasureAsync(state, run.Initial, candidate, [0], CancellationToken.None);
            return Assert.IsType<AgentEvidence<AgentGoalObservation>>(pair[run.Initial.RevisionId][0].Evidence);
        }
    }

    private sealed class OracleTagProvider(OracleTagRoleIndex? index) : IOracleTagRoleIndexProvider
    {
        public OracleTagRoleIndex? Index => index;
        public OracleTagRoleIndexLoadStatus LoadStatus =>
            index is null ? OracleTagRoleIndexLoadStatus.Missing : OracleTagRoleIndexLoadStatus.Loaded;

        public IReadOnlyList<string> GetRoles(Guid oracleId) =>
            index?.Roles.GetValueOrDefault(oracleId) ?? [];
    }

    /// <summary>Rejects missing Scryfall CardName permission before any provider work.</summary>
    [Fact]
    public async Task RoleCount_NoCardNamePermission_ZeroRequests()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();
        var spec = run.Spec with
        {
            Authorization = run.Spec.Authorization with
            {
                Providers =
                [
                    new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId] }
                ]
            }
        };

        var pair = await MeasurePairAsync(run, fixture, run.State with { RunSpec = spec });

        AssertOmitted(pair, "Sealed Scryfall CardName permission is required for role assignment.");
        Assert.Empty(fixture.Requests);
        Assert.Empty(fixture.CategoryInputs);
    }

    /// <summary>Uses builder resolution, so an unresolved card cannot contribute a zero count.</summary>
    [Fact]
    public async Task RoleCount_UnresolvedCardViaBuilder_OmittedThenRetriedAfterReopen()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture { UnresolvedName = run.Catalog.Names[Id(4)] };

        var pair = await MeasurePairAsync(run, fixture);

        Assert.NotNull(pair[run.Initial.RevisionId][0].Evidence);
        var result = pair[Id(999)][0];
        Assert.Null(result.Evidence);
        Assert.Equal($"Deck card {Id(4)} could not be resolved for role assignment.", result.OmissionReason);

        run.Reopen();
        using var reopenedFixture = new AgentRoleCountProducerFixture();
        var reopened = await MeasurePairAsync(run, reopenedFixture);

        Assert.Contains(run.Catalog.Names[Id(4)], Assert.Single(reopenedFixture.NameBatches));
        var reopenedResult = reopened[Id(999)][0];
        Assert.NotNull(reopenedResult.Evidence);
        Assert.Null(reopenedResult.OmissionReason);
    }

    /// <summary>Omits legacy or invalid sealed goals that lack a role subject.</summary>
    [Fact]
    public async Task RoleCount_NullSubject_Omitted()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(RoleCount()));
        using var fixture = new AgentRoleCountProducerFixture();
        var spec = run.Spec with { Goals = [RoleCount() with { Subject = null }] };

        var pair = await MeasurePairAsync(run, fixture, run.State with { RunSpec = spec });

        AssertOmitted(pair, "RoleCount subject is missing.");
    }

    private static AgentGoal RoleCount(string subject = "draw") =>
        new() { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = subject };

    private static AgentRunInitRequest GoalRequest(params AgentGoal[] goals)
    {
        var request = Request(AgentMode.Tune, Deck(100));
        return request with
        {
            Goals = goals,
            ToolSettings = request.ToolSettings with { Parameters = new Dictionary<string, string> { ["fixture"] = "sealed" } }
        };
    }

    private static async Task<AgentRevisionPreview> PreviewAsync(AgentWorkflowFixture run, AgentRoleCountProducerFixture fixture) =>
        Value(await run.WorkflowWithGoalEvidence(fixture.Create(run.Store, run.Catalog.Names))
            .PreviewAsync(run.RunId, new AgentRevisionChangeSet
            {
                BaseRevisionId = run.Initial.RevisionId,
                Adds = [Card(Id(4))],
                Removes = [Card(Island)]
            }, baselineEvidence: null, rationale: null, resolveCards: null, CancellationToken.None));

    private static Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasurePairAsync(
        AgentWorkflowFixture run, AgentRoleCountProducerFixture fixture, AgentRunState? state = null,
        CutLabCategoryLookupMode? categoryLookupMode = null)
    {
        var candidate = run.Initial with { RevisionId = Id(999), Entries = Deck(100, Card(Id(4))) };
        return fixture.Create(run.Store, run.Catalog.Names, categoryLookupMode).MeasureAsync(
            state ?? run.State, run.Initial, candidate, [0], CancellationToken.None);
    }

    private static void AssertOmitted(IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> pair, string reason)
    {
        Assert.Equal(2, pair.Count);
        Assert.All(pair.Values, goals =>
        {
            Assert.Null(goals[0].Evidence);
            Assert.Equal(reason, goals[0].OmissionReason);
        });
    }
}
