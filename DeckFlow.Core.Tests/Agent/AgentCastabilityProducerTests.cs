using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Web.Services.Bracket;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises CLI Castability evidence, provider authorization, and the shared measurement budget.</summary>
public sealed class AgentCastabilityProducerTests
{
    /// <summary>Reuses a baseline-scoped card fact and requests each missing ID once for the pair.</summary>
    [Fact]
    public async Task Castability_FactsCacheFirst_ScryfallOnlyForMisses()
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();
        var source = Facts(run);
        await source.CacheAsync(run, transport.DataDir, Island);
        var candidate = Candidate(run);

        var pair = await AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names)
            .MeasureAsync(run.State, run.Initial, candidate, [0], CancellationToken.None);

        AssertPairMeasured(pair);
        Assert.Equal<Guid>([Island], Assert.Single(source.Batches));
        Assert.Equal<Guid>([Id(1), Id(4), AgentWorkflowFixture.Commander], Assert.Single(transport.IdBatches).Order());
        Assert.Equal("/cards/collection", Assert.Single(transport.Requests).AbsolutePath);
    }

    /// <summary>Omitting CardId permission prevents cache, fallback, and transport work.</summary>
    [Fact]
    public async Task Castability_NoCardIdPermission_ZeroRequests()
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();
        var source = Facts(run);
        var state = run.State with
        {
            RunSpec = run.Spec with
            {
                Authorization = run.Spec.Authorization with
                {
                    Providers = [new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName] }]
                }
            }
        };

        var pair = await AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names, source)
            .MeasureAsync(state, run.Initial, Candidate(run), [0], CancellationToken.None);

        Assert.Equal(2, pair.Count);
        Assert.All(pair.Values, goals =>
        {
            Assert.Null(goals[0].Evidence);
            Assert.Equal("Sealed Scryfall CardId permission is required for castability.", goals[0].OmissionReason);
        });
        Assert.Empty(source.Batches);
        Assert.Empty(transport.Requests);
    }

    /// <summary>Stores both kinds and charges one Observation for the preview.</summary>
    [Fact]
    public async Task Castability_WithRoleCount_OneObservation()
    {
        using var run = NewRun(withRoleCount: true);
        using var transport = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, transport);
        var measurements = run.State.GoalMeasurements;

        Assert.Equal(1, run.State.GetChargedCost().Observations);
        foreach (var id in new[] { preview.Baseline.Revision.RevisionId, preview.Candidate.Revision.RevisionId })
        {
            Assert.Equal("goal-castability", Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurements[id][0].Evidence).Tool);
            Assert.Equal("goal-role-count", Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurements[id][1].Evidence).Tool);
        }

        Assert.Single(transport.IdBatches);
        Assert.Single(transport.Requests);
    }

    [Fact]
    public async Task Compare_SiblingPreviewsSameFacts_RemainComparable()
    {
        using var run = NewRun(withRoleCount: true);
        using var transport = new AgentRoleCountProducerFixture();

        var first = await PreviewAsync(run, transport);
        var second = await PreviewAsync(run, transport, addedCard: Id(5));

        var comparison = Value(run.Workflow.Compare(run.RunId, first.Id, second.Id));
        Assert.Equal(2, comparison.Goals.Count);
        Assert.All(comparison.Goals, goal => Assert.NotNull(goal.Measurement));
    }

    /// <summary>Concurrent producers measure using the first committed projection for each card.</summary>
    [Fact]
    public async Task Castability_ConcurrentFetches_BothMeasureWithFirstPinnedFacts()
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowSource = new AgentCastabilityProducerFixture(id =>
            AgentCastabilityProducerFixture.CardFacts(id, run.Catalog.Names[id], id == Island, id == AgentWorkflowFixture.Commander)
                with
            { OracleText = "Slow projection." })
        {
            BeforeResolveAsync = async token =>
            {
                started.SetResult();
                await release.Task.WaitAsync(token);
            }
        };
        var fastSource = Facts(run);
        var subsequentSource = Facts(run);
        var state = run.State;
        var candidate = Candidate(run);
        var slow = AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names, slowSource)
            .MeasureAsync(state, run.Initial, candidate, [0], deadline.Token);
        try
        {
            await started.Task.WaitAsync(deadline.Token);
            var fast = await AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names, fastSource)
                .MeasureAsync(state, run.Initial, candidate, [0], deadline.Token);
            AssertPairMeasured(fast);
            release.SetResult();
            var slowPair = await slow;
            AssertPairMeasured(slowPair);

            var pinned = await AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names, subsequentSource)
                .MeasureAsync(state, run.Initial, candidate, [0], deadline.Token);
            AssertPairMeasured(pinned);
            Assert.Equal(Assert.Single(fastSource.Batches).ToArray(), Assert.Single(slowSource.Batches).ToArray());
            Assert.Empty(subsequentSource.Batches);
            foreach (var id in fast.Keys)
            {
                var winner = Assert.IsType<AgentEvidence<AgentGoalObservation>>(fast[id][0].Evidence);
                Assert.Equal(winner.Diagnostic, Assert.IsType<AgentEvidence<AgentGoalObservation>>(slowPair[id][0].Evidence).Diagnostic);
                Assert.Equal(winner.Diagnostic, Assert.IsType<AgentEvidence<AgentGoalObservation>>(pinned[id][0].Evidence).Diagnostic);
            }
        }
        finally
        {
            release.TrySetResult();
            await slow;
        }
    }

    [Fact]
    public async Task Castability_RunReopened_OnlyFetchesUnpinnedCardFacts()
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();
        var facts = Facts(run);

        await PreviewAsync(run, transport, facts);
        await PreviewAsync(run, transport, facts, addedCard: Id(5));

        Assert.Equal(2, facts.Batches.Count);
        Assert.Equal(Id(5), Assert.Single(facts.Batches[1]));

        run.Reopen();
        var reopenedFacts = Facts(run);
        var reopened = await PreviewAsync(run, transport, reopenedFacts, addedCard: Id(5));

        Assert.Empty(reopenedFacts.Batches);
        Assert.NotNull(run.State.GoalMeasurements[reopened.Candidate.Revision.RevisionId][0].Evidence);
    }

    [Fact]
    public async Task GoalEvidence_ChangedCardFacts_DistinguishesSnapshotsForBothMeasures()
    {
        using var originalRun = NewRun(withRoleCount: true);
        using var identicalRun = NewRun(withRoleCount: true);
        using var refreshedRun = NewRun(withRoleCount: true);
        using var originalTransport = new AgentRoleCountProducerFixture();
        using var identicalTransport = new AgentRoleCountProducerFixture();
        using var refreshedTransport = new AgentRoleCountProducerFixture { SpellOracleText = "Draw three cards." };

        var original = await PreviewAsync(originalRun, originalTransport);
        var identical = await PreviewAsync(identicalRun, identicalTransport);
        var refreshed = await PreviewAsync(refreshedRun, refreshedTransport);

        foreach (var index in new[] { 0, 1 })
        {
            var originalBefore = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
                originalRun.State.GoalMeasurements[original.Baseline.Revision.RevisionId][index].Evidence);
            var originalAfter = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
                originalRun.State.GoalMeasurements[original.Candidate.Revision.RevisionId][index].Evidence);
            var identicalAfter = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
                identicalRun.State.GoalMeasurements[identical.Candidate.Revision.RevisionId][index].Evidence);
            var refreshedAfter = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
                refreshedRun.State.GoalMeasurements[refreshed.Candidate.Revision.RevisionId][index].Evidence);

            Assert.Null(AgentEvaluationEvidence.Compare(originalBefore, originalAfter));
            foreach (var other in new[] { identicalAfter, refreshedAfter })
            {
                Assert.NotEqual(originalAfter.Fingerprint.LocalContentHash, other.Fingerprint.LocalContentHash);
                Assert.Equal("Baseline and candidate have incompatible source fingerprints.",
                    AgentEvaluationEvidence.Compare(originalAfter, other));
            }
            Assert.Equal(originalAfter.Diagnostic, identicalAfter.Diagnostic);
            Assert.NotEqual(originalAfter.Diagnostic, refreshedAfter.Diagnostic);
        }
    }

    /// <summary>Seals the CLI envelope with the selected knowledge source and card-facts snapshot hash.</summary>
    [Theory]
    [InlineData(AgentProvider.Local, "local")]
    [InlineData(AgentProvider.ProductionCategories, "prod")]
    public async Task Castability_CliEnvelope_PassesCheckUnderLocalAndProd(AgentProvider knowledgeSource, string label)
    {
        using var run = NewRun(knowledgeSource: knowledgeSource);
        using var transport = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, transport);
        var (before, after) = CheckEnvelopes(run, preview);

        Assert.All(new[] { before, after }, evidence =>
        {
            Assert.Equal(label, evidence.Fingerprint.Source);
            Assert.False(string.IsNullOrWhiteSpace(evidence.Fingerprint.LocalContentHash));
            Assert.Equal(Now, evidence.ObservedAt);
        });
    }

    /// <summary>Checks both envelopes and their comparability with nonempty sealed settings.</summary>
    [Fact]
    public async Task Castability_BaselineCandidate_Comparable()
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, transport);
        var (before, after) = CheckEnvelopes(run, preview);

        Assert.Null(AgentEvaluationEvidence.Compare(before, after));
        Assert.StartsWith("Card facts SHA-256: ", before.Diagnostic);
        Assert.StartsWith("Card facts SHA-256: ", after.Diagnostic);
        Assert.NotEqual(before.Diagnostic, after.Diagnostic);
        Assert.All(new[] { before, after }, evidence =>
        {
            Assert.Equal("sealed", evidence.Settings.Parameters["fixture"]);
            Assert.Equal(run.Spec.ToolSettings.Seed, evidence.Settings.Seed);
        });
    }

    /// <summary>Omits the pair for a missing candidate fact and preserves RoleCount.</summary>
    [Fact]
    public async Task Castability_FactsGap_OmittedRoleCountStillMeasured()
    {
        using var run = NewRun(withRoleCount: true);
        using var transport = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, transport, Facts(run, missing: Id(4)));
        var measurements = run.State.GoalMeasurements;

        foreach (var id in new[] { preview.Baseline.Revision.RevisionId, preview.Candidate.Revision.RevisionId })
        {
            Assert.Null(measurements[id][0].Evidence);
            Assert.Equal("Castability card facts incomplete.", measurements[id][0].OmissionReason);
            Assert.NotNull(measurements[id][1].Evidence);
        }

        Assert.Equal(1, run.State.GetChargedCost().Observations);
    }

    /// <summary>Retries failed and incomplete lookups on a later revision, then reuses the complete facts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Castability_IncompleteFirstLookup_RetriesAndPinsCompleteFacts(bool truncated)
    {
        using var run = NewRun();
        using var transport = new AgentRoleCountProducerFixture();
        var target = Id(4);
        var firstSource = new AgentCastabilityProducerFixture(id => id == target && !truncated
            ? null
            : AgentCastabilityProducerFixture.CardFacts(id, run.Catalog.Names[id], id == Island, id == AgentWorkflowFixture.Commander)
                with
            { Truncated = id == target });
        var retrySource = Facts(run);
        var pinnedSource = Facts(run);
        var candidate = Candidate(run);

        var incomplete = await MeasureAsync(firstSource, candidate);
        Assert.All(incomplete.Values, goals => Assert.Equal("Castability card facts incomplete.", goals[0].OmissionReason));

        var recovered = await MeasureAsync(retrySource, candidate with { RevisionId = Id(998) });
        AssertPairMeasured(recovered);
        Assert.Equal<Guid>([target], Assert.Single(retrySource.Batches));

        var pinned = await MeasureAsync(pinnedSource, candidate with { RevisionId = Id(997) });
        AssertPairMeasured(pinned);
        Assert.Empty(pinnedSource.Batches);

        Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>> MeasureAsync(
            IAgentCardFacts source, AgentDeckRevision revision) =>
            AgentCastabilityProducerFixture.Create(run, transport, run.Catalog.Names, source)
                .MeasureAsync(run.State, run.Initial, revision, [0], CancellationToken.None);
    }

    /// <summary>Uses Cut Lab name resolution when the castability collection misses a printing ID.</summary>
    [Fact]
    public async Task Composite_CastabilityIdMiss_RoleCountFallsBackToCardName()
    {
        using var run = NewRun(withRoleCount: true);
        var target = Id(4);
        using var transport = new AgentRoleCountProducerFixture { UnresolvedId = target };

        var preview = await PreviewAsync(run, transport);
        var measurements = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId];

        Assert.Contains(target, Assert.Single(transport.IdBatches));
        Assert.Contains(run.Catalog.Names[target], Assert.Single(transport.NameBatches));
        Assert.Equal("Castability card facts incomplete.", measurements[0].OmissionReason);
        Assert.NotNull(measurements[1].Evidence);
    }

    /// <summary>Each producer fits on its own, but their combined requests exceed the shared cap.</summary>
    [Fact]
    public async Task Composite_SharedBudgetExceeded_BracketStillMeasured()
    {
        const int idRequests = 4;
        const int nameRequests = 5;
        using var castRun = NewRun(withRoleCount: true);
        using var roleRun = NewRun(withRoleCount: true);
        using var combinedRun = NewRun(withRoleCount: true, withBracket: true);
        using var castTransport = new AgentRoleCountProducerFixture();
        using var roleTransport = new AgentRoleCountProducerFixture();
        using var combinedTransport = new AgentRoleCountProducerFixture();
        var extraCards = Enumerable.Range(0, (idRequests - 1) * AgentCostTable.MaxScryfallCollectionIds + 1)
            .ToDictionary(index => Id(2000 + index), index => $"Fixture Role Card {index}");
        var names = combinedRun.Catalog.Names.Concat(extraCards).ToDictionary(pair => pair.Key, pair => pair.Value);
        var casts = await CreateCastability(castRun, castTransport)
            .MeasureAsync(castRun.State, castRun.Initial, CandidateWithExtraCards(castRun), [0], CancellationToken.None);
        AssertPairMeasured(casts);
        Assert.Equal(idRequests, castTransport.Requests.Count);

        var roles = await roleTransport.Create(roleRun.Store, names)
            .MeasureAsync(roleRun.State, roleRun.Initial, CandidateWithExtraCards(roleRun), [1], CancellationToken.None);
        Assert.Equal(2, roles.Count);
        Assert.All(roles.Values, goals => Assert.NotNull(goals[1].Evidence));
        Assert.Equal(nameRequests, roleTransport.Requests.Count);

        var producer = new AgentCompositeGoalEvidenceProducer(
            combinedTransport.Create(combinedRun.Store, names), CreateCastability(combinedRun, combinedTransport),
            new AgentBracketGoalProducer(combinedTransport.DataDir, names, TimeProvider.System,
                services => services.AddSingleton<IBracketClassificationService>(
                    new AgentBracketGoalProducerTests.BracketClassifier(combinedRun.Initial.RevisionId, 2, expectedTarget: 3))),
            () => combinedTransport.CreateTransport(names));
        var pair = await producer.MeasureAsync(combinedRun.State, combinedRun.Initial,
            CandidateWithExtraCards(combinedRun), [0, 1, 2], CancellationToken.None);

        Assert.Equal(2, pair.Count);
        Assert.All(pair.Values, goals =>
        {
            Assert.Equal(3, goals.Count);
            Assert.NotNull(goals[2].Evidence);
            Assert.Null(goals[2].OmissionReason);
            Assert.All(new[] { goals[0], goals[1] }, goal =>
            {
                Assert.Null(goal.Evidence);
                Assert.Equal("Observation request cap exceeded.", goal.OmissionReason);
            });
        });
        Assert.Equal(AgentCostTable.MaxDeckToolNestedRequests, combinedTransport.Requests.Count);
        Assert.Equal(idRequests, combinedTransport.IdBatches.Count);
        Assert.Equal(AgentCostTable.MaxDeckToolNestedRequests - idRequests, combinedTransport.NameBatches.Count);

        AgentCastabilityGoalProducer CreateCastability(AgentWorkflowFixture run, AgentRoleCountProducerFixture transport) =>
            AgentCastabilityProducerFixture.Create(run, transport, names, reuseRoleFacts: false);

        AgentDeckRevision CandidateWithExtraCards(AgentWorkflowFixture run) =>
            run.Initial with
            {
                RevisionId = Id(999),
                Entries = run.Initial.Entries.Concat(extraCards.Keys.Select(id => Card(id))).ToArray()
            };
    }

    [Fact]
    public async Task Composite_BracketBudgetExceeded_RoleCountAndCastabilityStillMeasured()
    {
        const string spellbookHost = "backend.commanderspellbook.com";
        using var run = NewRun(withRoleCount: true, withBracket: true);
        using var transport = new AgentRoleCountProducerFixture();
        var names = run.Catalog.Names;
        var producer = new AgentCompositeGoalEvidenceProducer(
            transport.Create(run.Store, names), AgentCastabilityProducerFixture.Create(run, transport, names),
            new AgentBracketGoalProducer(transport.DataDir, names, TimeProvider.System,
                services => services.AddSingleton<IBracketClassificationService>(provider =>
                    new AgentBracketGoalProducerTests.BracketClassifier(run.Initial.RevisionId, 2,
                        comboDataAvailable: false, expectedTarget: 3, request: async token =>
                        {
                            using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("commander-spellbook");
                            for (var attempt = 0; attempt <= AgentCostTable.MaxDeckToolNestedRequests; attempt++)
                            {
                                using var response = await client.GetAsync($"https://{spellbookHost}/", token);
                            }
                        }))),
            () => transport.CreateTransport(names));

        var pair = await producer.MeasureAsync(run.State, run.Initial, Candidate(run), [0, 1, 2], CancellationToken.None);

        Assert.Equal(2, pair.Count);
        Assert.All(pair.Values, goals =>
        {
            Assert.Equal(3, goals.Count);
            Assert.NotNull(goals[0].Evidence);
            Assert.NotNull(goals[1].Evidence);
            Assert.Null(goals[2].Evidence);
            Assert.Equal("Observation request cap exceeded.", goals[2].OmissionReason);
        });
        Assert.Equal(AgentCostTable.MaxDeckToolNestedRequests,
            transport.Requests.Count(uri => uri.Host == spellbookHost));
    }

    private static AgentWorkflowFixture NewRun(bool withRoleCount = false, AgentProvider knowledgeSource = AgentProvider.Local,
        bool withBracket = false)
    {
        var request = Request(AgentMode.Tune, Deck(100, Card(Id(1))));
        var castability = new AgentGoal
        {
            Kind = AgentGoalKind.Castability,
            Unit = AgentGoalUnit.PercentagePoints,
            Direction = AgentGoalDirection.Increase,
            Floor = 70
        };
        var goals = new List<AgentGoal> { castability };
        if (withRoleCount)
        {
            goals.Add(new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "draw" });
        }

        if (withBracket)
        {
            goals.Add(new AgentGoal { Kind = AgentGoalKind.Bracket, Unit = AgentGoalUnit.Count, Ceiling = 2 });
        }

        return new AgentWorkflowFixture(request with
        {
            Goals = goals,
            KnowledgeSource = knowledgeSource,
            Providers =
            [
                new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName] },
                new AgentProviderPermission { Provider = AgentProvider.ProductionCategories, AllowedData = [AgentProviderData.CardName] },
                .. request.Providers.Where(permission => withBracket && permission.Provider == AgentProvider.Spellbook)
            ],
            ToolSettings = request.ToolSettings with { Parameters = new Dictionary<string, string> { ["fixture"] = "sealed" } }
        });
    }

    private static AgentDeckRevision Candidate(AgentWorkflowFixture run) =>
        run.Initial with { RevisionId = Id(999), Entries = Deck(100, Card(Id(1)), Card(Id(4))) };

    private static AgentCastabilityProducerFixture Facts(AgentWorkflowFixture run, Guid? missing = null) =>
        new(id => id == missing ? null
            : AgentCastabilityProducerFixture.CardFacts(id, run.Catalog.Names[id], id == Island, id == AgentWorkflowFixture.Commander));

    private static AgentCompositeGoalEvidenceProducer Composite(AgentWorkflowFixture run,
        AgentRoleCountProducerFixture transport, IReadOnlyDictionary<Guid, string> names, IAgentCardFacts? fake = null) =>
        new(transport.Create(run.Store, names), AgentCastabilityProducerFixture.Create(run, transport, names, fake),
            new AgentBracketGoalProducer(transport.DataDir, names, TimeProvider.System),
            () => transport.CreateTransport(names));

    private static async Task<AgentRevisionPreview> PreviewAsync(AgentWorkflowFixture run,
        AgentRoleCountProducerFixture transport, IAgentCardFacts? fake = null, Guid? addedCard = null) =>
        Value(await run.WorkflowWithGoalEvidence(Composite(run, transport, run.Catalog.Names, fake))
            .PreviewAsync(run.RunId, new AgentRevisionChangeSet
            {
                BaseRevisionId = run.Initial.RevisionId,
                Adds = [Card(addedCard ?? Id(4))],
                Removes = [Card(Island)]
            }, baselineEvidence: null, rationale: null, resolveCards: null, CancellationToken.None));

    private static void AssertPairMeasured(IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> pair)
    {
        Assert.Equal(2, pair.Count);
        Assert.All(pair.Values, goals => Assert.NotNull(goals[0].Evidence));
    }

    private static (AgentEvidence<AgentGoalObservation> Before, AgentEvidence<AgentGoalObservation> After) CheckEnvelopes(
        AgentWorkflowFixture run, AgentRevisionPreview preview)
    {
        var baseline = preview.Baseline.Revision;
        var candidate = preview.Candidate.Revision;
        var measurements = run.State.GoalMeasurements;
        var before = Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurements[baseline.RevisionId][0].Evidence);
        var after = Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurements[candidate.RevisionId][0].Evidence);
        var request = new AgentEvaluationRequest
        {
            Spec = run.Spec,
            Baseline = preview.Baseline,
            Candidate = preview.Candidate,
            EvidenceWindowStart = run.Spec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = Now,
            EvaluatedAt = Now
        };

        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, baseline, before));
        Assert.Empty(AgentEvaluationEvidence.CheckProblems(request, candidate, after));
        return (before, after);
    }
}
