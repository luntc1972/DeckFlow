using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using Xunit;
using Status = DeckFlow.Core.Agent.AgentSpellbookPackageStatus;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentPackageEvidenceWriteTests
{
    [Fact]
    public void Attach_Witness_RewritesSamePreviewAndProposalGate()
    {
        using var fixture = new Fixture();
        var evidence = fixture.Observe();

        var attached = Require(fixture.Attach(evidence.EvidenceId));

        Assert.Equal(fixture.Preview.Id, attached.Id);
        AssertPin(attached, evidence.EvidenceId);
        var proposal = Assert.Single(fixture.Reader.ReadProposals(fixture.RunGuid).Value!);
        Assert.Equal(attached.Id, proposal.PreviewId);
        AssertPin(proposal.Preview, evidence.EvidenceId);
    }

    /// <summary>Refuses to attach an otherwise selectable proof when the candidate lacks the package card.</summary>
    [Fact]
    public void Attach_MissingRequiredPackageCard_IsRefusedWithoutWriting()
    {
        using var fixture = new Fixture(preAttachmentArtifact: true, cutPackageCard: true);
        var evidence = fixture.Observe();

        fixture.AssertAttachRefused(evidence.EvidenceId, AgentErrorCode.InvalidRunInput);
    }

    /// <summary>Leaves a cut package unpinned through evaluation and replay and blocks apply.</summary>
    [Fact]
    public void MissingRequiredPackageCard_EvaluateAndReplayLeaveEvidenceUnpinned()
    {
        using var fixture = new Fixture(preAttachmentArtifact: true, cutPackageCard: true);
        var evidence = fixture.Observe();
        fixture.AssertAttachRefused(evidence.EvidenceId, AgentErrorCode.InvalidRunInput);

        var evaluated = Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new()));
        Assert.Null(evaluated.Candidate.PackageEvidence);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence);

        var replayed = Require(fixture.Workflow.Preview(fixture.RunId, fixture.Preview.Changes));
        Assert.Equal(fixture.Preview.Id, replayed.Id);
        Assert.Null(replayed.Candidate.PackageEvidence);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence);

        Assert.NotNull(fixture.Workflow.Apply(fixture.RunId, replayed.Id).Error);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence);
        Assert.Equal(fixture.Preview.Baseline.Revision.RevisionId, fixture.State.CurrentRevisionId);
    }

    [Fact]
    public void Attach_StaleBase_LeavesObservationChargeAndPreviewIntact()
    {
        using var fixture = new Fixture();
        var evidence = fixture.Observe();
        fixture.AdvanceBase();

        fixture.AssertAttachRefused(evidence.EvidenceId, AgentErrorCode.StaleRevision);
        Assert.Equal(1, fixture.State.GetChargedCost().Observations);
    }

    [Fact]
    public void Attach_ObservationForAnotherCandidate_IsRefused()
    {
        using var fixture = new Fixture();
        var evidence = fixture.Observe(target: fixture.Preview.Baseline.Revision);

        fixture.AssertAttachRefused(evidence.EvidenceId, AgentErrorCode.InvalidRunInput);
    }

    [Fact]
    public void Attach_ObservationOtherThanSelected_IsRefused()
    {
        using var fixture = new Fixture();
        var first = fixture.Observe().EvidenceId;
        var second = fixture.Observe().EvidenceId;
        var ids = new[] { first, second }.Order().ToArray();

        fixture.AssertAttachRefused(ids[1], AgentErrorCode.InvalidRunInput);
        AssertPin(Require(fixture.Attach(ids[0])), ids[0]);
    }

    [Fact]
    public void Attach_ConflictingObservations_RefusesBoth()
    {
        using var fixture = new Fixture();
        var witness = fixture.Observe();
        var absent = fixture.Observe(Status.NotListed);

        fixture.AssertAttachRefused(witness.EvidenceId, AgentErrorCode.InvalidRunInput);
        fixture.AssertAttachRefused(absent.EvidenceId, AgentErrorCode.InvalidRunInput);
    }

    [Fact]
    public void Attach_FailedObservation_IsRefused()
    {
        using var fixture = new Fixture();
        var failed = fixture.Observe(failed: true);

        fixture.AssertAttachRefused(failed.EvidenceId, AgentErrorCode.InvalidRunInput);
    }

    [Fact]
    public void Attach_FailedResponseFromAnotherPendingObservation_KeepsGoodEvidence()
    {
        using var fixture = new Fixture();
        var good = fixture.Reserve();
        var pending = fixture.Reserve();
        fixture.Observe(reservation: good);
        Require(fixture.Attach(good.ReservationId));
        fixture.Observe(failed: true, reservation: pending);

        fixture.AssertAttachRefused(pending.ReservationId, AgentErrorCode.InvalidRunInput);
        AssertPin(fixture.Stored, good.ReservationId);
        AssertPin(Require(fixture.Attach(good.ReservationId)), good.ReservationId);
        Assert.Equal(2, fixture.State.GetChargedCost().Observations);
    }

    [Fact]
    public async Task GoalRefresh_DraftStartedBeforeAttach_UsesPinWhenSaving()
    {
        using var fixture = new Fixture();
        var evidence = fixture.Observe();
        using var reachedAssessment = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        fixture.BeforeAssessment = () =>
        {
            reachedAssessment.Set();
            Assert.True(resume.Wait(TimeSpan.FromSeconds(15)));
        };
        var refresh = Task.Run(() => fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, null));
        try
        {
            Assert.True(reachedAssessment.Wait(TimeSpan.FromSeconds(15)));
            AssertPin(Require(fixture.Attach(evidence.EvidenceId)), evidence.EvidenceId);
        }
        finally
        {
            resume.Set();
            await refresh;
        }

        AssertPin(Require(await refresh), evidence.EvidenceId);
        AssertPin(fixture.Stored, evidence.EvidenceId);
    }

    [Fact]
    public void Apply_PreviewReadBeforeAttach_UsesStoredPinInDecisionArtifact()
    {
        using var fixture = new Fixture();
        var read = fixture.Stored;
        Assert.Null(read.Candidate.PackageEvidence);
        var evidence = fixture.Observe();
        Require(fixture.Attach(evidence.EvidenceId));

        AssertPin(fixture.Apply(read.Id), evidence.EvidenceId);
    }

    [Fact]
    public void Apply_EditedPinWithIntactObservation_RewritesValidPin()
    {
        using var fixture = new Fixture();
        var evidence = fixture.Observe();
        var attached = Require(fixture.Attach(evidence.EvidenceId));
        fixture.EditPin(attached.Candidate.PackageEvidence!);

        AssertPin(fixture.Apply(attached.Id), evidence.EvidenceId);
        AssertPin(fixture.Stored, evidence.EvidenceId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_EditedPinWithoutWitnessingObservation_IsBlocked(bool settledFallback)
    {
        using var fixture = new Fixture();
        var original = fixture.MakeEvidence(Guid.NewGuid(), fixture.Preview.Candidate.Revision, Status.Witnessed, failed: false);
        fixture.EditPin(AgentPackageEvidence.FromObservation(original, original.ComboInventory!));
        var fallback = settledFallback ? fixture.Observe(Status.NotListed) : null;

        var result = fixture.Workflow.Apply(fixture.RunId, fixture.Preview.Id);

        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, result.Error);
        var stored = fixture.Stored;
        Assert.Equal(fallback?.EvidenceId, stored.Candidate.PackageEvidence?.EvidenceId);
        Assert.Contains(stored.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.RequiredPackage
            && gate.Status == AgentEvaluationGateStatus.Unknown);
        Assert.Equal(fixture.Preview.Baseline.Revision.RevisionId, fixture.State.CurrentRevisionId);
    }

    [Fact]
    public void LegacyProoflessCallerEvidence_ReplaysAndAppliesWithSameGate()
    {
        using var fixture = new Fixture();
        var observation = fixture.MakeEvidence(Guid.NewGuid(), fixture.Preview.Candidate.Revision, Status.Witnessed, failed: false);
        var legacy = AgentPackageEvidence.FromObservation(observation, observation.ComboInventory! with { Proof = null });
        var evaluated = Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new() { Packages = legacy }));
        var replayed = Require(fixture.Workflow.Preview(fixture.RunId, fixture.Preview.Changes));
        var applied = fixture.Apply(replayed.Id);

        foreach (var preview in new[] { evaluated, replayed, applied })
        {
            Assert.Equal(legacy.EvidenceId, preview.Candidate.PackageEvidence?.EvidenceId);
            Assert.Null(preview.Candidate.PackageEvidence!.Result!.Proof);
            AssertPackagePassed(preview);
        }
    }

    /// <summary>Stores the most recent proofless package evidence explicitly supplied to Evaluate.</summary>
    [Fact]
    public void Evaluate_SecondCallerLegacyEvidence_ReplacesStoredLegacyEvidence()
    {
        using var fixture = new Fixture();
        var observation = fixture.MakeEvidence(Guid.NewGuid(), fixture.Preview.Candidate.Revision, Status.Witnessed, failed: false);
        var first = AgentPackageEvidence.FromObservation(observation, observation.ComboInventory! with { Proof = null });
        var second = first with { EvidenceId = Guid.NewGuid() };

        Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new() { Packages = first }));
        Assert.Equal(first.EvidenceId, fixture.Stored.Candidate.PackageEvidence?.EvidenceId);

        Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new() { Packages = second }));
        Assert.Equal(second.EvidenceId, fixture.Stored.Candidate.PackageEvidence?.EvidenceId);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence!.Result!.Proof);
    }

    /// <summary>Discards caller proofless evidence when the candidate's stored observations disagree.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Evaluate_ConflictingObservations_RejectsCallerLegacyEvidence(bool hasEditedPin)
    {
        using var fixture = new Fixture();
        var witnessed = fixture.Observe();
        fixture.Observe(Status.NotListed);
        if (hasEditedPin)
        {
            fixture.EditPin(AgentPackageEvidence.FromObservation(witnessed, witnessed.ComboInventory!));
        }

        var legacy = AgentPackageEvidence.FromObservation(witnessed, witnessed.ComboInventory! with { Proof = null });
        var evaluated = Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new() { Packages = legacy }));

        Assert.Null(evaluated.Candidate.PackageEvidence);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, fixture.Workflow.Apply(fixture.RunId, fixture.Preview.Id).Error);
        Assert.Null(fixture.Stored.Candidate.PackageEvidence);
    }

    /// <summary>Replaces an edited pin with an intact observation when available or the caller's proofless evidence otherwise.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Evaluate_EditedPin_PrefersStoredObservationOverCallerLegacyEvidence(bool hasObservation)
    {
        using var fixture = new Fixture();
        var observation = hasObservation ? fixture.Observe() : null;
        var original = observation
            ?? fixture.MakeEvidence(Guid.NewGuid(), fixture.Preview.Candidate.Revision, Status.Witnessed, failed: false);
        fixture.EditPin(AgentPackageEvidence.FromObservation(original, original.ComboInventory!));
        var legacy = AgentPackageEvidence.FromObservation(original, original.ComboInventory! with { Proof = null }) with
        {
            EvidenceId = Guid.NewGuid()
        };

        var evaluated = Require(fixture.Workflow.Evaluate(fixture.RunId, fixture.Preview.Id, null, new() { Packages = legacy }));

        foreach (var preview in new[] { evaluated, fixture.Stored })
        {
            var evidence = Assert.IsType<AgentEvidence<AgentComboInventory>>(preview.Candidate.PackageEvidence);
            Assert.Equal(observation?.EvidenceId ?? legacy.EvidenceId, evidence.EvidenceId);
            Assert.Equal(hasObservation, evidence.Result?.Proof is not null);
            Assert.Equal(observation?.ComboInventory?.Proof?.ProofHash, evidence.Result?.Proof?.ProofHash);
            AssertPackagePassed(preview);
        }
    }

    [Fact]
    public void Analyze_AttachDoesNotWriteAndReplayStillWorks()
    {
        using var fixture = new Fixture(AgentMode.Analyze);
        var evidence = fixture.Observe(target: fixture.Preview.Candidate.Revision);

        fixture.AssertAttachRefused(evidence.EvidenceId, AgentErrorCode.AnalyzeOperationUnavailable);
        var replay = Require(fixture.Workflow.Preview(fixture.RunId, fixture.Preview.Changes));
        Assert.Equal(fixture.Preview.Id, replay.Id);
        Assert.Null(replay.Candidate.PackageEvidence);
    }

    [Fact]
    public void ReserveCandidate_ValidatesIdHashAndBaseAndChargesOnce()
    {
        using var fixture = new Fixture();
        var candidate = fixture.Preview.Candidate.Revision;
        Assert.Equal(AgentErrorCode.StaleRevision,
            fixture.Store.Reserve(fixture.RunId, AgentOperation.Observe, fixture.Source, candidate.RevisionId).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, fixture.ReserveCandidate(Guid.NewGuid(), candidate.DeckHash).Error);
        Assert.Equal(AgentErrorCode.InvalidRunInput, fixture.ReserveCandidate(candidate.RevisionId, new string('f', 64)).Error);
        Assert.Equal(0, fixture.State.GetChargedCost().Observations);

        Assert.Equal(AgentOperation.Observe, fixture.Reserve().Operation);
        Assert.Equal(fixture.Source, fixture.State.ObservationSource);
        fixture.AdvanceBase();

        Assert.Equal(AgentErrorCode.StaleRevision, fixture.ReserveCandidate(candidate.RevisionId, candidate.DeckHash).Error);
        Assert.Equal(1, fixture.State.GetChargedCost().Observations);
    }

    [Fact]
    public void PreAttachmentStateAndArtifact_OpenAndReplayWithUnchangedHashes()
    {
        using var fixture = new Fixture(preAttachmentArtifact: true);
        var before = fixture.State;
        var hash = before.RevisionPreviews[fixture.Preview.Id];
        var stateBytes = fixture.StateBytes();
        var artifactPath = AgentRunStore.BlobPath(fixture.RunDirectory, hash);
        var artifactBytes = File.ReadAllBytes(artifactPath);

        var reopened = fixture.OpenStore();
        var replay = Require(fixture.NewWorkflow(reopened).Preview(fixture.RunId, fixture.Preview.Changes));
        var after = Require(reopened.Open(fixture.RunId));

        Assert.Equal(fixture.Preview.Id, replay.Id);
        Assert.Equal(fixture.Preview.Candidate.Revision.DeckHash, replay.Candidate.Revision.DeckHash);
        Assert.Equal(JsonSerializer.Serialize(before, AgentRunStore.JsonOptions),
            JsonSerializer.Serialize(after, AgentRunStore.JsonOptions));
        Assert.Equal(hash, after.RevisionPreviews[replay.Id]);
        Assert.Equal(stateBytes, fixture.StateBytes());
        Assert.Equal(artifactBytes, File.ReadAllBytes(artifactPath));
    }

    [Fact]
    public void Apply_PreviouslyRejectedPackageCompletion_ReassessesAndKeepsRejectArtifact()
    {
        using var fixture = new Fixture(AgentMode.Tune, preAttachmentArtifact: true, completePackage: true);
        const string oldReason = "No measured improvement or supported qualitative benefit was found.";
        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, fixture.Preview.Evaluation.Decision);
        Assert.Equal(oldReason, fixture.Preview.Evaluation.Reason);
        Require(fixture.Workflow.Reject(fixture.RunId, fixture.Preview.Id, oldReason));
        var rejected = Assert.Single(fixture.State.Decisions, decision => decision.Operation == AgentOperation.Reject);
        var rejectedHash = Assert.Single(rejected.EvidenceHashes);
        Assert.Equal(fixture.State.RevisionPreviews[fixture.Preview.Id], rejectedHash);

        var applied = fixture.Apply(fixture.Preview.Id);

        Assert.Equal(AgentEvaluationDecision.Accepted, applied.Evaluation.Decision);
        Assert.Contains($"Required package '{Fixture.PackageId}'", applied.Evaluation.Reason);
        Assert.Equal(fixture.Preview.Candidate.Revision.RevisionId, fixture.State.CurrentRevisionId);
        Assert.Equal(JsonSerializer.Serialize(rejected), JsonSerializer.Serialize(
            Assert.Single(fixture.State.Decisions, decision => decision.Operation == AgentOperation.Reject)));
        var rejectedArtifact = AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(fixture.RunDirectory, rejectedHash);
        Assert.Equal(JsonSerializer.Serialize(fixture.Preview), JsonSerializer.Serialize(rejectedArtifact));
        Assert.NotEqual(rejectedHash, fixture.State.RevisionPreviews[fixture.Preview.Id]);
        Assert.Equal(fixture.Preview.Id, fixture.Stored.Id);
        Assert.Equal(AgentEvaluationDecision.Accepted, fixture.Stored.Evaluation.Decision);
        Assert.Equal(applied.Evaluation.Reason, fixture.Stored.Evaluation.Reason);
    }

    private static void AssertPin(AgentRevisionPreview preview, Guid evidenceId)
    {
        Assert.Equal(evidenceId, preview.Candidate.PackageEvidence?.EvidenceId);
        Assert.True(AgentSpellbookProof.IsEligibleForAttach(preview.Candidate.PackageEvidence!));
        AssertPackagePassed(preview);
    }

    private static void AssertPackagePassed(AgentRevisionPreview preview)
    {
        Assert.DoesNotContain(preview.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.RequiredPackage);
        Assert.Contains(preview.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Passed
            && gate.Reason == "Common deck validation and required package checks passed.");
    }

    private static T Require<T>(AgentRunStoreResult<T> result) where T : class
    {
        Assert.True(result.Error is null, $"{result.Error}: {result.Diagnostic}");
        return Assert.IsType<T>(result.Value);
    }

    private sealed class Fixture : IDisposable
    {
        internal const string PackageId = "required-package";
        private static readonly AgentCardQuantity PackageCard = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
        private readonly string _root = Directory.CreateTempSubdirectory("deckflow-package-writes-").FullName;
        private readonly Clock _clock;
        private readonly Facts _facts = new();
        private readonly AgentRunSpec _spec;
        private readonly IReadOnlyDictionary<Guid, string> _names = new Dictionary<Guid, string>
        {
            [AgentRunReaderFixture.Commander] = "Fixture Commander",
            [AgentRunReaderFixture.Land] = "Island",
            [AgentRunReaderFixture.First] = "Fixture First",
            [AgentRunReaderFixture.Second] = "Fixture Second"
        };

        internal Fixture(AgentMode mode = AgentMode.Trim, bool preAttachmentArtifact = false, bool cutPackageCard = false, bool completePackage = false)
        {
            var cut = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
            var deck = completePackage ? AgentRunReaderFixture.Deck(100, cut)
                : AgentRunReaderFixture.Deck(mode == AgentMode.Analyze ? 100 : 101, PackageCard, cut);
            using var seed = new AgentRunReaderFixture(deck, mode == AgentMode.Analyze ? AgentMode.Tune : mode,
                constraints: new()
                {
                    RequiredPackages = [new() { Id = PackageId, Cards = [PackageCard], RequiresSpellbookEvidence = !completePackage }]
                });
            var spec = seed.State.RunSpec;
            _spec = spec with
            {
                Mode = mode,
                ToolSettings = mode == AgentMode.Analyze
                    ? spec.ToolSettings with
                    {
                        Parameters = new Dictionary<string, string>
                        { [AgentToolSettings.AnalyzeMaxLineageDepth] = "4" }
                    }
                    : spec.ToolSettings,
                Authorization = spec.Authorization with { Mode = mode }
            };
            _clock = new Clock(seed.Initial.CreatedAt);
            Store = OpenStore();
            Require(Store.Create(_spec, seed.Initial, []));
            Workflow = NewWorkflow(Store);
            var removed = cutPackageCard ? PackageCard : cut;
            var changes = completePackage || mode == AgentMode.Analyze
                ? new AgentRevisionChangeSet
                {
                    BaseRevisionId = seed.Initial.RevisionId,
                    Removes = [cut],
                    Adds = [completePackage ? PackageCard : AgentRunReaderFixture.Card(AgentRunReaderFixture.Land)]
                }
                : new AgentRevisionChangeSet { BaseRevisionId = seed.Initial.RevisionId, Removes = [removed] };
            Preview = preAttachmentArtifact
                ? WritePreAttachmentArtifact(seed.Initial, changes,
                    completePackage ? [.. deck.Where(card => card != cut), PackageCard] : deck.Where(card => card != removed).ToArray(),
                    completePackage)
                : Require(Workflow.Preview(RunId, changes));
        }

        private AgentRevisionPreview WritePreAttachmentArtifact(
            AgentDeckRevision initial, AgentRevisionChangeSet changes, AgentCardQuantity[] entries, bool completePackage)
        {
            // Why: Seed the old persisted shape directly so the new workflow only opens and replays it.
            var reservation = Require(Store.Reserve(RunId, AgentOperation.Preview));
            var baseline = new AgentEvaluationRevision
            {
                Revision = initial,
                Validation = new() { Status = AgentDeckValidationStatus.Pass, TotalCardCount = completePackage ? 100 : 101, Failures = [], Unknowns = [] }
            };
            var candidate = baseline with
            {
                Revision = initial with
                {
                    RevisionId = reservation.ReservationId,
                    BaseRevisionId = initial.RevisionId,
                    Entries = entries,
                    DeckHash = AgentRunStore.RevisionContentHash(entries)
                },
                Validation = baseline.Validation with { TotalCardCount = 100 }
            };
            return Require(Store.SaveRevisionPreview(RunId, new()
            {
                Id = AgentRunStore.RevisionContentHash(changes),
                Changes = changes,
                Baseline = baseline,
                Candidate = candidate,
                Evaluation = new()
                {
                    Decision = completePackage ? AgentEvaluationDecision.ExplorationOnly : AgentEvaluationDecision.Accepted,
                    Reason = completePackage ? "No measured improvement or supported qualitative benefit was found." : "Stored evaluation.",
                    Gates = []
                }
            }, reservation.ReservationId));
        }

        internal AgentRunStore Store { get; }
        internal AgentRevisionWorkflow Workflow { get; }
        internal AgentRevisionPreview Preview { get; }
        internal Guid RunGuid => _spec.RunId;
        internal string RunId => RunGuid.ToString("D");
        internal string RunDirectory => Path.Combine(_root, "agent-runs", RunId);
        internal AgentRunState State => Require(Store.Open(RunId));
        internal AgentRevisionPreview Stored => Require(Store.ReadRevisionPreview(RunId, Preview.Id));
        internal AgentRunStoreReader Reader => new(_root, new Probe(), _clock);
        internal AgentObservationSourceContext Source => new()
        {
            Source = _spec.Authorization.KnowledgeSource,
            ContextHash = new string('a', 64)
        };

        internal Action? BeforeAssessment { set => _facts.BeforeAssessment = value; }

        internal AgentRunStore OpenStore() => new(_root, new Probe(), _clock);

        internal AgentRevisionWorkflow NewWorkflow(AgentRunStore store) =>
            new(store, new AgentDeckValidator(_facts, _facts), _names);

        internal byte[] StateBytes() => File.ReadAllBytes(Path.Combine(RunDirectory, AgentRunStore.StateFileName));

        internal AgentRunStoreResult<AgentRevisionPreview> Attach(Guid id) =>
            Workflow.AttachPackageEvidence(RunId, Preview.Id, id);

        internal void AssertAttachRefused(Guid id, AgentErrorCode error)
        {
            var before = StateBytes();
            Assert.Equal(error, Attach(id).Error);
            Assert.Equal(before, StateBytes());
        }

        internal AgentRunStoreResult<AgentReservation> ReserveCandidate(Guid candidateId, string hash) =>
            Store.ReservePreviewPackageObservation(RunId, Preview.Id, candidateId, hash, Source);

        internal AgentReservation Reserve()
        {
            var candidate = Preview.Candidate.Revision;
            return Require(ReserveCandidate(candidate.RevisionId, candidate.DeckHash));
        }

        internal AgentEvidence<JsonElement> Observe(
            Status status = Status.Witnessed, bool failed = false, AgentDeckRevision? target = null,
            AgentReservation? reservation = null)
        {
            reservation ??= target is null ? Reserve() : Require(Store.Reserve(RunId, AgentOperation.Observe));
            var evidence = MakeEvidence(reservation.ReservationId, target ?? Preview.Candidate.Revision, status, failed);
            Require(Store.Complete(RunId, reservation.ReservationId,
                failed ? AgentReservationStatus.Failed : AgentReservationStatus.Succeeded, evidence, null, null));
            return evidence;
        }

        internal AgentEvidence<JsonElement> MakeEvidence(Guid id, AgentDeckRevision target, Status status, bool failed)
        {
            var witness = new AgentComboPath
            {
                Id = PackageId,
                Authority = AgentAuthority.Source,
                IsVerified = true,
                Pieces = [new() { CardId = PackageCard.CardId, DeckZone = PackageCard.Zone, Quantity = PackageCard.Quantity }]
            };
            var proof = new AgentSpellbookProof
            {
                RequestHash = "fixture-request",
                Coverage = AgentSpellbookCoverage.Exact,
                Scan = AgentSpellbookScan.Complete,
                PackageResults = [new() { PackageId = PackageId, Status = status, Witnesses = status == Status.Witnessed ? [witness] : [] }]
            };
            return new()
            {
                EvidenceId = id,
                DeckRevisionId = target.RevisionId,
                IntentRevisionId = target.IntentRevisionId,
                DeckHash = target.DeckHash,
                Provider = AgentProvider.Spellbook,
                Tool = "spellbook",
                Settings = _spec.ToolSettings,
                ParameterHash = "fixture-parameters",
                ObservedAt = _clock.GetUtcNow(),
                Fingerprint = new() { Source = "local", LocalVersion = "fixture" },
                Status = failed ? AgentEvidenceStatus.Unavailable : AgentEvidenceStatus.Available,
                Completeness = AgentEvidenceCompleteness.Complete,
                Freshness = AgentEvidenceFreshness.Fresh,
                Result = JsonSerializer.SerializeToElement(new { }),
                ComboInventory = failed ? null : new()
                {
                    MatchesDeckRevision = true,
                    Proof = proof with { ProofHash = proof.ComputeHash() },
                    Included = status == Status.Witnessed ? [witness] : []
                }
            };
        }

        internal AgentRevisionPreview Apply(string previewId)
        {
            var state = Require(Workflow.Apply(RunId, previewId));
            var decision = state.Decisions.Last();
            Assert.Equal(AgentOperation.Apply, decision.Operation);
            return AgentRunStore.LoadRevisionArtifact<AgentRevisionPreview>(RunDirectory, Assert.Single(decision.EvidenceHashes));
        }

        internal void EditPin(AgentEvidence<AgentComboInventory> evidence)
        {
            var preview = Stored;
            var inventory = evidence.Result!;
            var edited = evidence with { Result = inventory with { Proof = inventory.Proof! with { ProofHash = "edited" } } };
            Require(Store.SaveRevisionPreview(RunId, preview with
            {
                Candidate = preview.Candidate with { PackageEvidence = edited }
            }, reservationId: null));
        }

        internal void AdvanceBase()
        {
            var baseline = Preview.Baseline.Revision;
            Require(Store.Apply(RunId, baseline.RevisionId, baseline with
            {
                RevisionId = Guid.NewGuid(),
                BaseRevisionId = baseline.RevisionId,
                CreatedAt = _clock.GetUtcNow()
            }));
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class Facts : IAgentCommanderFacts, IModularCardLegalityCatalog
    {
        internal Action? BeforeAssessment;

        public AgentCommanderFacts? GetFacts(Guid cardId)
        {
            Interlocked.Exchange(ref BeforeAssessment, null)?.Invoke();
            return cardId == AgentRunReaderFixture.Commander
                ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
                : null;
        }

        public ModularCardLegalityFacts GetFacts(string normalizedCardName) =>
            new() { ColorIdentity = ["U"], IsBanned = false, IsSingletonExempt = normalizedCardName == "island" };
    }
}
