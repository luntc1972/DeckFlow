using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises saved rulings through the role-count evidence producer.</summary>
public sealed class AgentRoleCountProducerRulingsTests
{
    private const string DeckName = "fixture-deck";
    private static readonly Guid Spell = Id(4);

    /// <summary>Counts an added role on a card shared by both revisions.</summary>
    [Fact]
    public async Task MeasureAsync_AddedRoleOnSharedCard_CountsBothRevisions()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reads = 0;
        var reader = CreateReader(folder.Path, createStore: path =>
        {
            reads++;
            return new RulingsStore(path, TimeProvider.System);
        });

        AssertCounts(await MeasureAsync(run, fixture, reader), 0, 0);
        Assert.Equal(1, reads);
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);
        AssertCounts(await MeasureAsync(run, fixture, reader), 1, 1);
        Assert.Equal(2, reads);
    }

    /// <summary>Stops counting a card when its existing role is removed.</summary>
    [Fact]
    public async Task MeasureAsync_RemovedRole_DropsCount()
    {
        using var run = CreateRun(["draw"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);

        AssertCounts(await MeasureAsync(run, fixture, reader), 1, 1);
        SaveRuling(folder, run.Catalog.Names[Spell], remove: ["draw"]);
        AssertCounts(await MeasureAsync(run, fixture, reader), 0, 0);
    }

    /// <summary>Ignores a saved ruling on the commander.</summary>
    [Fact]
    public async Task MeasureAsync_RulingOnCommander_LeavesCountUnchanged()
    {
        using var run = CreateRun(["ramp", "draw"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);

        var control = await MeasureAsync(run, fixture, reader);
        AssertCounts(control, 0, 0);
        AssertCounts(control, 1, 1, goalIndex: 1);
        SaveRuling(folder, run.Catalog.Names[AgentWorkflowFixture.Commander], add: ["ramp"]);
        SaveRuling(folder, run.Catalog.Names[Spell], remove: ["draw"]);

        var result = await MeasureAsync(run, fixture, reader);

        AssertCounts(result, 0, 0);
        AssertCounts(result, 0, 0, goalIndex: 1);
    }

    /// <summary>Applies a ruling only to the revision that contains the named card.</summary>
    [Fact]
    public async Task MeasureAsync_RulingOnCandidateOnlyCard_ChangesOnlyCandidateCount()
    {
        using var run = CreateRun(["ramp"], includeSpell: false);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);
        var candidateEntries = Deck(100, Card(Spell));

        AssertCounts(await MeasureAsync(run, fixture, reader, candidateEntries), 0, 0);
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);
        AssertCounts(await MeasureAsync(run, fixture, reader, candidateEntries), 0, 1);
    }

    /// <summary>Checks that the sanitizer discards incompatible interaction additions.</summary>
    [Fact]
    public async Task MeasureAsync_ConflictingInteractionRoles_LeavesBothCountsUnchanged()
    {
        using var run = CreateRun(["interaction-targeted", "interaction-mass", "draw"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);
        AssertCounts(await MeasureAsync(run, fixture, reader), 1, 1, goalIndex: 2);
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["interaction-targeted", "interaction-mass"], remove: ["draw"]);

        var result = await MeasureAsync(run, fixture, reader);

        AssertCounts(result, 0, 0, goalIndex: 0);
        AssertCounts(result, 0, 0, goalIndex: 1);
        AssertCounts(result, 0, 0, goalIndex: 2);
    }

    /// <summary>Checks that a ruling cannot make a basic land count as ramp.</summary>
    [Fact]
    public async Task MeasureAsync_RampRulingOnLand_LeavesRampCountUnchanged()
    {
        using var run = CreateRun(["ramp", "draw"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);
        AssertCounts(await MeasureAsync(run, fixture, reader), 1, 1, goalIndex: 1);
        SaveRuling(folder, run.Catalog.Names[Island], add: ["ramp"]);
        SaveRuling(folder, run.Catalog.Names[Spell], remove: ["draw"]);

        var result = await MeasureAsync(run, fixture, reader);

        AssertCounts(result, 0, 0);
        AssertCounts(result, 0, 0, goalIndex: 1);
    }

    /// <summary>Checks that the full pinned type line blocks a ramp addition to a land back face.</summary>
    [Fact]
    public async Task MeasureAsync_RampRulingOnLandBackFace_LeavesRampCountUnchanged()
    {
        using var run = CreateRun(["ramp", "lands", "draw"]);
        using var fixture = new AgentRoleCountProducerFixture { SpellHasTransformLandBack = true };
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);
        var control = await MeasureAsync(run, fixture, reader);
        AssertCounts(control, 0, 0, goalIndex: 0);
        AssertCounts(control, 98, 98, goalIndex: 1);
        AssertCounts(control, 1, 1, goalIndex: 2);

        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"], remove: ["draw"]);

        var result = await MeasureAsync(run, fixture, reader);

        AssertCounts(result, 0, 0);
        AssertCounts(result, 0, 0, goalIndex: 2);
    }

    /// <summary>Checks that an enabler addition needs an active trigger family.</summary>
    [Fact]
    public async Task MeasureAsync_EnablerRulingWithoutActiveTriggers_LeavesCountUnchanged()
    {
        using var run = CreateRun(["enablers", "draw"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var reader = CreateReader(folder.Path);
        AssertCounts(await MeasureAsync(run, fixture, reader), 1, 1, goalIndex: 1);
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["enablers"], remove: ["draw"]);

        var result = await MeasureAsync(run, fixture, reader);

        AssertCounts(result, 0, 0);
        AssertCounts(result, 0, 0, goalIndex: 1);
    }

    /// <summary>Checks the evidence when either the reader or its deck name is absent.</summary>
    [Fact]
    public async Task MeasureAsync_NoReaderOrDeckName_LeavesResponseHashNull()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);
        var unnamedReader = CreateReader(folder.Path, deckName: null,
            createStore: _ => throw new InvalidOperationException("An unnamed reader must not create a store."));

        foreach (var reader in new AgentRunDeckRulings?[] { null, unnamedReader })
        {
            var result = await MeasureAsync(run, fixture, reader);
            AssertCounts(result, 0, 0);
            Assert.All(result, goals => Assert.Null(Evidence(goals[0]).Fingerprint.ResponseHash));
        }
    }

    /// <summary>Checks that read problems preserve available evidence and have distinct identities.</summary>
    [Fact]
    public async Task MeasureAsync_RulingsReadProblems_CountsWithoutRulingsAndRecordsDistinctHashes()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        using var unreadable = new RulingsTestFolder();
        File.WriteAllText(System.IO.Path.Combine(unreadable.Path, "cutlab-rulings.json"), "{invalid JSON");
        var readers = new[]
        {
            CreateReader(folder.Path),
            CreateReader(null),
            CreateReader(System.IO.Path.Combine(folder.Path, "missing")),
            CreateReader(unreadable.Path)
        };

        var hashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reader in readers)
        {
            var result = await MeasureAsync(run, fixture, reader);
            AssertCounts(result, 0, 0);
            var hash = Assert.IsType<string>(Evidence(result[0][0]).Fingerprint.ResponseHash);
            Assert.Equal(hash, Evidence(result[1][0]).Fingerprint.ResponseHash);
            Assert.True(hashes.Add(hash));
        }
    }

    /// <summary>Checks that a saved ruling cannot mask an unresolved card.</summary>
    [Fact]
    public async Task MeasureAsync_RulingPresentWithUnresolvedCard_PreservesOmissionReason()
    {
        using var run = CreateRun(["ramp"]);
        var unresolved = Id(5);
        using var fixture = new AgentRoleCountProducerFixture { UnresolvedName = run.Catalog.Names[unresolved] };
        using var folder = new RulingsTestFolder();
        var candidateEntries = Deck(100, Card(Spell), Card(unresolved));
        var reader = CreateReader(folder.Path);
        var control = await MeasureAsync(run, fixture, reader, candidateEntries);

        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);
        var ruled = await MeasureAsync(run, fixture, reader, candidateEntries);

        Assert.Equal(0m, Evidence(control[0][0]).Result!.Value);
        Assert.Equal(1m, Evidence(ruled[0][0]).Result!.Value);
        Assert.Equal($"Deck card {unresolved} could not be resolved for role assignment.", control[1][0].OmissionReason);
        Assert.Equal(control[1][0].OmissionReason, ruled[1][0].OmissionReason);
        Assert.Null(ruled[1][0].Evidence);
    }

    /// <summary>Checks which ruling changes affect the response fingerprint.</summary>
    [Fact]
    public async Task MeasureAsync_RoleAndReasonChanges_OnlyRoleChangeAltersResponseHash()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var name = run.Catalog.Names[Spell];
        var reader = CreateReader(folder.Path);
        var control = await MeasureAsync(run, fixture);
        SaveRuling(folder, name, add: ["ramp"]);
        var first = await MeasureAsync(run, fixture, reader);
        var repeated = await MeasureAsync(run, fixture, reader);
        SaveRuling(folder, name, add: ["ramp"], reason: "Updated fixture explanation.");
        var reasonChanged = await MeasureAsync(run, fixture, reader);
        SaveRuling(folder, name, add: ["protection"], reason: "Updated fixture explanation.");
        var roleChanged = await MeasureAsync(run, fixture, reader);

        var hash = Assert.IsType<string>(Evidence(first[0][0]).Fingerprint.ResponseHash);
        var changedHash = Assert.IsType<string>(Evidence(roleChanged[0][0]).Fingerprint.ResponseHash);
        Assert.NotEqual(hash, changedHash);
        for (var revision = 0; revision < control.Length; revision++)
        {
            var unruled = Evidence(control[revision][0]);
            Assert.Null(unruled.Fingerprint.ResponseHash);
            Assert.Equal(hash, Evidence(first[revision][0]).Fingerprint.ResponseHash);
            Assert.Equal(hash, Evidence(repeated[revision][0]).Fingerprint.ResponseHash);
            Assert.Equal(hash, Evidence(reasonChanged[revision][0]).Fingerprint.ResponseHash);
            Assert.Equal(changedHash, Evidence(roleChanged[revision][0]).Fingerprint.ResponseHash);
            foreach (var pair in new[] { first, repeated, reasonChanged, roleChanged })
            {
                var ruled = Evidence(pair[revision][0]);
                Assert.Equal(unruled.ParameterHash, ruled.ParameterHash);
                Assert.Equal(unruled.Fingerprint.LocalContentHash, ruled.Fingerprint.LocalContentHash);
                Assert.Null(ruled.Fingerprint.ResponseObservedAt);
            }
        }
    }

    /// <summary>Checks that cancellation requested during the synchronous read aborts measurement.</summary>
    [Fact]
    public async Task MeasureAsync_CancelledDuringRulingsRead_ThrowsOperationCanceledException()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        using var cancellation = new CancellationTokenSource();
        var reader = CreateReader(folder.Path, createStore: configuredFolder =>
        {
            cancellation.Cancel();
            return new RulingsStore(configuredFolder, TimeProvider.System);
        });

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            MeasureAsync(run, fixture, reader, cancellationToken: cancellation.Token));
        Assert.Empty(fixture.Requests);
    }

    /// <summary>Checks that changing an applied role invalidates stored evidence while editing its reason does not.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_AppliedRoleChanges_ReturnsTrueOnlyForRoleChange()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var name = run.Catalog.Names[Spell];
        SaveRuling(folder, name, add: ["ramp"]);
        var producer = fixture.Create(run.Store, run.Catalog.Names, deckRulings: CreateReader(folder.Path));
        var candidate = ReplayCandidate(run);
        var state = await MeasureForReplayAsync(run, producer, candidate);

        Assert.False(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        SaveRuling(folder, name, add: ["ramp"], reason: "Updated fixture explanation.");
        Assert.False(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        SaveRuling(folder, name, add: ["protection"]);
        Assert.True(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
    }

    /// <summary>Checks that absent and unnamed readers leave stored evidence current without opening a rulings store.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_NullOrUnnamedReader_ReturnsFalseWithoutOpeningStore()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var candidate = ReplayCandidate(run);
        var withoutReader = fixture.Create(run.Store, run.Catalog.Names);
        var state = await MeasureForReplayAsync(run, withoutReader, candidate);
        var storeCalls = 0;
        var reader = CreateReader(folder.Path, deckName: null, createStore: _ =>
        {
            storeCalls++;
            throw new InvalidOperationException("The store must not be opened for an unnamed deck.");
        });
        var unnamed = fixture.Create(run.Store, run.Catalog.Names, deckRulings: reader);

        Assert.False(await withoutReader.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        Assert.False(await unnamed.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        Assert.Equal(0, storeCalls);
    }

    /// <summary>Checks that requesting only a Bracket goal does not read rulings for stored role-count evidence.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_OnlyBracketRequested_ReturnsFalseWithoutOpeningStore()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100, Card(Spell))) with
        {
            DeckName = DeckName,
            Goals =
            [
                new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "ramp" },
                new AgentGoal { Kind = AgentGoalKind.Bracket, Unit = AgentGoalUnit.Count, Ceiling = 2 }
            ]
        });
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var candidate = ReplayCandidate(run);
        var state = await MeasureForReplayAsync(run, fixture.Create(run.Store, run.Catalog.Names), candidate);
        Evidence(state.GoalMeasurements[candidate.RevisionId][0]);
        var storeCalls = 0;
        var reader = CreateReader(folder.Path, createStore: _ =>
        {
            storeCalls++;
            throw new InvalidOperationException("The store must not be opened for a Bracket goal.");
        });
        var producer = fixture.Create(run.Store, run.Catalog.Names, deckRulings: reader);

        Assert.False(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [1], CancellationToken.None));
        Assert.Equal(0, storeCalls);
    }

    /// <summary>Checks that a readable rulings file invalidates evidence from a failed read or with no response hash.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_ReadableRulingsWithUnreadableOrMissingStoredIdentity_ReturnsTrue()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var rulingsPath = System.IO.Path.Combine(folder.Path, "cutlab-rulings.json");
        File.WriteAllText(rulingsPath, "{invalid JSON");
        var producer = fixture.Create(run.Store, run.Catalog.Names, deckRulings: CreateReader(folder.Path));
        var candidate = ReplayCandidate(run);
        var unreadable = await MeasureForReplayAsync(run, producer, candidate);
        var withoutHash = await MeasureForReplayAsync(run, fixture.Create(run.Store, run.Catalog.Names), candidate);
        Assert.NotNull(Evidence(unreadable.GoalMeasurements[candidate.RevisionId][0]).Fingerprint.ResponseHash);
        Assert.Null(Evidence(withoutHash.GoalMeasurements[candidate.RevisionId][0]).Fingerprint.ResponseHash);

        File.Delete(rulingsPath);
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);

        Assert.True(await producer.HasOutdatedEvidenceAsync(unreadable, run.Initial, candidate, [0], CancellationToken.None));
        Assert.True(await producer.HasOutdatedEvidenceAsync(withoutHash, run.Initial, candidate, [0], CancellationToken.None));
    }

    /// <summary>Checks that an omission on one revision does not invalidate current evidence on the other.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_OmissionBesideCurrentEvidence_ReturnsFalse()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var producer = fixture.Create(run.Store, run.Catalog.Names, deckRulings: CreateReader(folder.Path));
        var candidate = ReplayCandidate(run);
        var measured = await producer.MeasureAsync(run.State, run.Initial, candidate, [0], CancellationToken.None);
        var state = run.State with
        {
            GoalMeasurements = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>(measured)
            {
                [candidate.RevisionId] = new Dictionary<int, AgentGoalMeasurement>
                {
                    [0] = new() { OmissionReason = "Fixture omission." }
                }
            }
        };

        Assert.False(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        SaveRuling(folder, run.Catalog.Names[Spell], add: ["ramp"]);
        Assert.True(await producer.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
    }

    /// <summary>Checks that the composite reports the role-count producer's freshness answer.</summary>
    [Fact]
    public async Task HasOutdatedEvidenceAsync_CompositeProducer_MatchesRoleCountAnswer()
    {
        using var run = CreateRun(["ramp"]);
        using var fixture = new AgentRoleCountProducerFixture();
        using var folder = new RulingsTestFolder();
        var names = run.Catalog.Names;
        var roleCount = fixture.Create(run.Store, names, deckRulings: CreateReader(folder.Path));
        var composite = new AgentCompositeGoalEvidenceProducer(
            roleCount, AgentCastabilityProducerFixture.Create(run, fixture, names),
            new AgentBracketGoalProducer(fixture.DataDir, names, TimeProvider.System));
        var candidate = ReplayCandidate(run);
        var state = await MeasureForReplayAsync(run, roleCount, candidate);

        Assert.False(await roleCount.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        Assert.False(await composite.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        SaveRuling(folder, names[Spell], add: ["ramp"]);
        Assert.True(await roleCount.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
        Assert.True(await composite.HasOutdatedEvidenceAsync(state, run.Initial, candidate, [0], CancellationToken.None));
    }

    private static AgentDeckRevision ReplayCandidate(AgentWorkflowFixture run) =>
        run.Initial with { RevisionId = Id(999) };

    private static async Task<AgentRunState> MeasureForReplayAsync(
        AgentWorkflowFixture run, AgentRoleCountGoalProducer producer, AgentDeckRevision candidate) =>
        run.State with
        {
            GoalMeasurements = await producer.MeasureAsync(run.State, run.Initial, candidate, [0], CancellationToken.None)
        };

    private static AgentWorkflowFixture CreateRun(string[] roles, bool includeSpell = true) =>
        new(Request(AgentMode.Tune, includeSpell ? Deck(100, Card(Spell)) : Deck(100)) with
        {
            DeckName = DeckName,
            Goals = roles.Select(role => new AgentGoal
            {
                Kind = AgentGoalKind.RoleCount,
                Unit = AgentGoalUnit.Count,
                Subject = role
            }).ToArray()
        });

    private static AgentRunDeckRulings CreateReader(string? folder, string? deckName = DeckName,
        Func<string, RulingsStore>? createStore = null) =>
        new(deckName, name => name == RulingsFolderResolver.EnvironmentVariableName ? folder : null, new VolumeProbe(),
            createStore ?? (path => new RulingsStore(path, TimeProvider.System)));

    private static void SaveRuling(RulingsTestFolder folder, string cardName, string[]? add = null,
        string[]? remove = null, string reason = "Fixture ruling.") =>
        new RulingsStore(folder.Path, TimeProvider.System).Save(new RulingException
        {
            Name = cardName,
            Add = add ?? [],
            Remove = remove ?? [],
            Reason = reason
        }, saveToWaitingList: false, deckName: DeckName, nameChecked: true, savedBy: RulingSavedBy.Owner);

    private static async Task<IReadOnlyDictionary<int, AgentGoalMeasurement>[]> MeasureAsync(
        AgentWorkflowFixture run, AgentRoleCountProducerFixture fixture, AgentRunDeckRulings? reader = null,
        IReadOnlyList<AgentCardQuantity>? candidateEntries = null, CancellationToken cancellationToken = default)
    {
        var candidate = run.Initial with { RevisionId = Id(999), Entries = candidateEntries ?? run.Initial.Entries };
        var indexes = Enumerable.Range(0, run.Spec.Goals.Count).ToArray();
        var pair = await fixture.Create(run.Store, run.Catalog.Names, deckRulings: reader)
            .MeasureAsync(run.State, run.Initial, candidate, indexes, cancellationToken);
        return [pair[run.Initial.RevisionId], pair[candidate.RevisionId]];
    }

    private static void AssertCounts(IReadOnlyDictionary<int, AgentGoalMeasurement>[] pair,
        decimal baseline, decimal candidate, int goalIndex = 0)
    {
        Assert.Equal(baseline, Evidence(pair[0][goalIndex]).Result!.Value);
        Assert.Equal(candidate, Evidence(pair[1][goalIndex]).Result!.Value);
    }

    private static AgentEvidence<AgentGoalObservation> Evidence(AgentGoalMeasurement measurement)
    {
        var evidence = Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurement.Evidence);
        Assert.Equal(AgentEvidenceStatus.Available, evidence.Status);
        return evidence;
    }

    private sealed class VolumeProbe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
