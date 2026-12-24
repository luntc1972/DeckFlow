using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;
using Action = DeckFlow.Core.Agent.AgentPackageCheckAction;
using Reason = DeckFlow.Core.Agent.AgentPackageVerificationReason;
using Status = DeckFlow.Core.Agent.AgentPackageVerificationStatus;
using PackageStatus = DeckFlow.Core.Agent.AgentSpellbookPackageStatus;
using Facts = DeckFlow.Core.Agent.AgentPackageVerificationPolicy.Facts;
using Attempt = DeckFlow.Core.Agent.AgentPackageVerificationPolicy.Attempt;
using Selection = DeckFlow.Core.Agent.AgentPackageEvidenceSelectionResult;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentPackageVerificationTests
{
    private const string PackageId = "combo";
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly AgentCardQuantity Card = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
    private static readonly AgentCardQuantity OtherCard = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);

    /// <summary>Reports the serialized status, reason, and diagnostic for each package verification outcome.</summary>
    [Theory]
    [InlineData(Status.NotRequired)]
    [InlineData(Status.Deferred)]
    [InlineData(Status.Verified)]
    [InlineData(Status.NotListed)]
    [InlineData(Status.Unsupported, Reason.QuantityAboveOne)]
    [InlineData(Status.Unsupported, Reason.RequiredConditionsPresent)]
    [InlineData(Status.Incomplete, Reason.Conflict)]
    [InlineData(Status.Incomplete, Reason.CoverageNotExact)]
    [InlineData(Status.Incomplete, Reason.ScanIncomplete)]
    [InlineData(Status.Incomplete, Reason.EvidenceNotUsable)]
    [InlineData(Status.Failed, Reason.ProviderFailure)]
    [InlineData(Status.Failed, Reason.NestedRequestLimit)]
    [InlineData(Status.Failed, Reason.DeadlineDuringCall)]
    [InlineData(Status.Failed, Reason.ObservationNotRecorded)]
    [InlineData(Status.NotAttempted, Reason.ObservationRefused)]
    [InlineData(Status.NotAttempted, Reason.BaseNotCurrent)]
    [InlineData(Status.NotAttempted, Reason.OtherGateFailed)]
    [InlineData(Status.NotAttempted, Reason.PackageCardsMissing)]
    [InlineData(Status.NotAttempted, Reason.CardNameMissing)]
    [InlineData(Status.NotAttempted, Reason.CardNameDuplicate)]
    [InlineData(Status.NotAttempted, Reason.NoSpellbookPermission)]
    [InlineData(Status.NotAttempted, Reason.NoObservationBudget)]
    public void ReportsClosedStatusAndReasonNames(Status status, Reason? reason = null)
    {
        var facts = new Facts(
            NotRequired: status == Status.NotRequired,
            Deferred: status == Status.Deferred,
            AllUnsupported: status == Status.Unsupported,
            UnsupportedReason: status == Status.Unsupported ? reason : null,
            PackageCardsMissing: reason == Reason.PackageCardsMissing,
            BaseNotCurrent: reason == Reason.BaseNotCurrent,
            ObservationBlocker: reason);
        var selection = status switch
        {
            Status.Verified => Selected(),
            Status.NotListed => Selected(settled: true),
            Status.Incomplete when reason == Reason.Conflict => Conflict(),
            _ => null
        };
        var attempt = status switch
        {
            Status.Failed => new Attempt(Failure: reason),
            Status.Incomplete when reason != Reason.Conflict => new Attempt(Evidence: new()
            {
                Result = new() { Proof = Proof(PackageStatus.Unknown, reason) }
            }),
            _ => null
        };
        var result = reason is Reason.ObservationRefused or Reason.ObservationNotRecorded
            ? AgentPackageVerificationPolicy.UnrecordedObservation(
                AgentErrorCode.RunStorageFailure, charged: reason == Reason.ObservationNotRecorded)
            : AgentPackageVerificationPolicy.Derive(facts, selection, attempt);
        if (reason is Reason.ObservationRefused or Reason.ObservationNotRecorded)
        {
            Assert.Equal(nameof(AgentErrorCode.RunStorageFailure), result.Diagnostic);
        }
        Assert.Equal(status, result.Status);
        Assert.Equal(reason, result.Reason);
        Assert.False(string.IsNullOrWhiteSpace(result.Diagnostic));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.Equal(status.ToString(), json.RootElement.GetProperty("Status").GetString());
        Assert.Equal(reason?.ToString(), json.RootElement.GetProperty("Reason").GetString());

        if (reason == Reason.CoverageNotExact)
        {
            Assert.Equal(AgentSpellbookCoverageReason.EntryNotSent, result.CoverageReason);
            Assert.Null(result.ScanReasons);
        }

        if (reason == Reason.ScanIncomplete)
        {
            Assert.Equal(AgentSpellbookScanReason.MoreResults, Assert.Single(result.ScanReasons!));
        }
    }

    [Fact]
    public void Precedence1_EarlyExitBeforeUnsupported()
    {
        Assert.Equal(Status.NotRequired, Derive(new(NotRequired: true, AllUnsupported: true)).Status);
        Assert.Equal(Status.Deferred, Derive(new(Deferred: true, AllUnsupported: true)).Status);
    }

    [Fact]
    public void Precedence2_UnsupportedBeforeMissingCards() =>
        Assert.Equal(Status.Unsupported, Derive(new(AllUnsupported: true,
            UnsupportedReason: Reason.QuantityAboveOne, PackageCardsMissing: true)).Status);

    [Fact]
    public void Precedence3_MissingCardsBeforePin() =>
        Assert.Equal(Reason.PackageCardsMissing, Derive(new(PackageCardsMissing: true), Selected(pin: true)).Reason);

    [Fact]
    public void Precedence4_PinBeforeStaleBase() =>
        Assert.Equal(Status.Verified, Derive(new(BaseNotCurrent: true), Selected(pin: true)).Status);

    [Fact]
    public void Precedence5_StaleBaseBeforeConflict() =>
        Assert.Equal(Reason.BaseNotCurrent, Derive(new(BaseNotCurrent: true), Conflict()).Reason);

    [Fact]
    public void Precedence6_ConflictBeforeSelection() =>
        Assert.Equal(Reason.Conflict, Derive(new(), Selected() with { HasConflict = true }).Reason);

    [Fact]
    public void Precedence7_SelectionBeforeSuccessfulAttempt() =>
        Assert.Equal(Status.Verified, Derive(new(), Selected(), new()).Status);

    [Theory]
    [InlineData(false, Status.Unsupported, Reason.QuantityAboveOne)]
    [InlineData(true, Status.NotListed, null)]
    public void SelectedAnswerForMixedSupportedAndUnsupportedPackages(bool settled, Status status, Reason? reason)
    {
        var result = Derive(new(UnsupportedReason: Reason.QuantityAboveOne), Selected(settled: settled));
        Assert.Equal(status, result.Status);
        Assert.Equal(reason, result.Reason);
    }

    [Fact]
    public void Precedence8_SuccessBeforePlanningBlocker() =>
        Assert.Equal(Reason.EvidenceNotUsable, Derive(new(ObservationBlocker: Reason.NoObservationBudget), latest: new()).Reason);

    [Fact]
    public void Precedence9_FailureBeforePlanningBlocker() =>
        Assert.Equal(Reason.ProviderFailure, Derive(new(ObservationBlocker: Reason.NoObservationBudget),
            latest: new(Failure: Reason.ProviderFailure)).Reason);

    [Fact]
    public void Precedence10_PlanningBlockerOrUnattempted()
    {
        Assert.Equal(Reason.NoObservationBudget, Derive(new(ObservationBlocker: Reason.NoObservationBudget)).Reason);
        Assert.Equal(Status.NotAttempted, Derive(new()).Status);
        Assert.Null(Derive(new()).Reason);
    }

    [Theory]
    [InlineData(AgentMode.Analyze, "supported", Action.NothingToDo, Status.NotRequired)]
    [InlineData(AgentMode.Trim, "no evidence", Action.NothingToDo, Status.NotRequired)]
    [InlineData(AgentMode.Build, "supported", Action.NothingToDo, Status.Deferred)]
    [InlineData(AgentMode.Trim, "quantity", Action.None, Status.Unsupported, Reason.QuantityAboveOne)]
    [InlineData(AgentMode.Trim, "conditions", Action.None, Status.Unsupported, Reason.RequiredConditionsPresent)]
    public void PlansEarlyExitsThroughStore(AgentMode mode, string package, Action action, Status status, Reason? reason = null)
    {
        using var run = new Run(mode: mode, package: package);
        AssertPlan(run.Plan(), action, status, reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void MissingSealedQuantityPreventsSelection(int quantity)
    {
        var cards = quantity == 0 ? new[] { OtherCard } : new[] { Card with { Quantity = quantity }, OtherCard };
        using var run = new Run(cards: cards);
        run.Observe(PackageStatus.Witnessed);
        AssertPlan(run.Plan(), Action.None, Status.NotAttempted, Reason.PackageCardsMissing);
    }

    [Fact]
    public void SelectsWitnessingObservation()
    {
        using var run = new Run();
        var id = run.Observe(PackageStatus.Witnessed);
        Assert.Equal(id, AssertPlan(run.Plan(), Action.Attach, Status.Verified).EvidenceId);
    }

    [Theory]
    [InlineData(PackageStatus.Witnessed, false, false)]
    [InlineData(PackageStatus.NotListed, false, false)]
    [InlineData(PackageStatus.Witnessed, true, false)]
    [InlineData(PackageStatus.Witnessed, false, true)]
    public void StaleBasePrecedesObservations(PackageStatus status, bool failed, bool conflicting)
    {
        using var run = new Run();
        run.Observe(status);
        if (failed)
        {
            run.Observe(PackageStatus.Unknown, failure: Reason.ProviderFailure);
        }
        if (conflicting)
        {
            run.Observe(PackageStatus.NotListed);
            AssertPlan(run.Plan(), Action.None, Status.Incomplete, Reason.Conflict);
        }

        run.AdvanceBase();
        AssertPlan(run.Plan(), Action.None, Status.NotAttempted, Reason.BaseNotCurrent);
    }

    [Theory]
    [InlineData(false, 1, Reason.NoSpellbookPermission)]
    [InlineData(true, 0, Reason.NoObservationBudget)]
    public void ReportsAuthorizationAndBudgetBlockers(bool permission, int budget, Reason reason)
    {
        using var run = new Run(permission: permission, budget: budget);
        AssertPlan(run.Plan(), Action.None, Status.NotAttempted, reason);
    }

    [Theory]
    [InlineData(Reason.CardNameMissing)]
    [InlineData(Reason.CardNameDuplicate)]
    public void UsesCommittedCatalogNames(Reason reason)
    {
        using var run = new Run(nameProblem: reason);
        AssertPlan(run.Plan(), Action.None, Status.NotAttempted, reason);
    }

    [Theory]
    [InlineData(AgentEvaluationGateStatus.Diagnostic, Action.Observe, null)]
    [InlineData(AgentEvaluationGateStatus.Failed, Action.None, Reason.OtherGateFailed)]
    public void UsesConformGateClassification(AgentEvaluationGateStatus gate, Action action, Reason? reason)
    {
        using var run = new Run(gate: gate);
        AssertPlan(run.Plan(), action, Status.NotAttempted, reason);
    }

    /// <summary>A missing card from a package without an evidence requirement blocks observation for an intact package.</summary>
    [Fact]
    public void MissingCardInPackageWithoutEvidenceRequirement_BlocksObservation()
    {
        using var run = new Run(cards: [
            AgentRunReaderFixture.Card(AgentRunReaderFixture.Commander, zone: AgentZone.CommandZone), Card
        ], gate: AgentEvaluationGateStatus.Failed, missingPackageWithoutEvidence: true);

        AssertPlan(run.Plan(), Action.None, Status.NotAttempted, Reason.OtherGateFailed);
    }

    [Fact]
    public void ValidPinSurvivesStaleBaseAndReportsDisagreement()
    {
        using var run = new Run();
        run.Observe(PackageStatus.Witnessed, pin: true);
        run.Observe(PackageStatus.NotListed);
        run.AdvanceBase();
        var plan = AssertPlan(run.Plan(), Action.Pinned, Status.Verified);
        Assert.Contains("disagree", plan.PackageVerification.Diagnostic);
    }

    [Fact]
    public void PlansFirstObservation()
    {
        using var run = new Run();
        Assert.Equal(run.Preview.Candidate.Revision.RevisionId,
            AssertPlan(run.Plan(), Action.Observe, Status.NotAttempted).Candidate!.RevisionId);
    }

    [Theory]
    [InlineData(2, Action.Observe)]
    [InlineData(1, Action.None)]
    public void RetryPreservesStatusWhenBudgetChanges(int budget, Action action)
    {
        using var run = new Run(budget: budget);
        run.Observe(PackageStatus.Witnessed, invalid: true);
        AssertPlan(run.Plan(), action, Status.Incomplete, Reason.EvidenceNotUsable);
    }

    [Theory]
    [InlineData(Reason.ProviderFailure)]
    [InlineData(Reason.NestedRequestLimit)]
    [InlineData(Reason.DeadlineDuringCall)]
    public void MapsPersistedFailureAndPlansRetry(Reason reason)
    {
        using var run = new Run();
        run.Observe(PackageStatus.Unknown, failure: reason);
        AssertPlan(run.Plan(), Action.Observe, Status.Failed, reason);
    }

    [Fact]
    public void LatestReservationBreaksTimestampTiesWhenSuccessAndFailureAlternate()
    {
        using var run = new Run(budget: 3);
        run.Observe(PackageStatus.Unknown, failure: Reason.ProviderFailure);
        run.Observe(PackageStatus.Unknown);
        AssertPlan(run.Plan(), Action.Observe, Status.Incomplete, Reason.EvidenceNotUsable);
        run.Observe(PackageStatus.Unknown, failure: Reason.NestedRequestLimit);
        AssertPlan(run.Plan(), Action.None, Status.Failed, Reason.NestedRequestLimit);
    }

    private static AgentPackageCheckPlan AssertPlan(AgentPackageCheckPlan plan, Action action, Status status, Reason? reason = null)
    {
        Assert.Equal(action, plan.Action);
        Assert.Equal(status, plan.PackageVerification.Status);
        Assert.Equal(reason, plan.PackageVerification.Reason);
        if (action != Action.Attach)
        {
            Assert.Null(plan.EvidenceId);
        }
        if (action != Action.Observe)
        {
            Assert.Null(plan.Candidate);
        }

        return plan;
    }

    private static AgentPackageVerification Derive(Facts facts, Selection? selection = null, Attempt? latest = null) =>
        AgentPackageVerificationPolicy.Derive(facts, selection, latest);

    private static Selection Selected(bool pin = false, bool settled = false) =>
        new(new(), settled ? Selection.Answer.Settled : Selection.Answer.Verifying,
            pin ? Selection.SlotState.ValidPin : Selection.SlotState.Empty, false, []);

    private static Selection Conflict() => new(null, null, Selection.SlotState.Empty, true, []);

    private static AgentSpellbookProof Proof(PackageStatus status, Reason? reason = null)
    {
        var proof = new AgentSpellbookProof
        {
            Coverage = reason == Reason.CoverageNotExact ? AgentSpellbookCoverage.Unsupported : AgentSpellbookCoverage.Exact,
            CoverageReason = reason == Reason.CoverageNotExact ? AgentSpellbookCoverageReason.EntryNotSent : null,
            Scan = reason is Reason.CoverageNotExact or Reason.ScanIncomplete ? AgentSpellbookScan.Incomplete : AgentSpellbookScan.Complete,
            ScanReasons = reason is Reason.CoverageNotExact or Reason.ScanIncomplete ? [AgentSpellbookScanReason.MoreResults] : [],
            RequestHash = "request",
            PackageResults = [new()
            {
                PackageId = PackageId, Status = status,
                Witnesses = status == PackageStatus.Witnessed ? [new AgentComboPath { Id = "witness" }] : []
            }]
        };
        return proof with { ProofHash = proof.ComputeHash() };
    }

    private sealed class Run : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("deckflow-package-check-").FullName;
        private readonly AgentRunStore _store;
        private readonly AgentRevisionWorkflow _workflow;
        private readonly AgentRunSpec _spec;
        private string RunId => _spec.RunId.ToString("D");

        internal Run(AgentMode mode = AgentMode.Trim, string package = "supported",
            AgentCardQuantity[]? cards = null, bool permission = true, int budget = 2,
            Reason? nameProblem = null, AgentEvaluationGateStatus? gate = null, bool missingPackageWithoutEvidence = false)
        {
            var entries = new[]
            {
                AgentRunReaderFixture.Card(AgentRunReaderFixture.Commander, zone: AgentZone.CommandZone),
                Card, OtherCard
            };
            using var fixture = new AgentRunReaderFixture(entries, mode == AgentMode.Analyze ? AgentMode.Tune : mode);
            var initial = fixture.Initial;
            var spec = fixture.State.RunSpec;
            var required = new AgentRequiredPackage
            {
                Id = PackageId,
                Cards = [package == "quantity" ? Card with { Quantity = 2 } : Card],
                RequiresSpellbookEvidence = package != "no evidence",
                RequiredConditions = package == "conditions" ? ["when cast"] : []
            };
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
                Constraints = spec.Constraints with
                {
                    RequiredPackages = missingPackageWithoutEvidence
                        ? [required, new() { Id = "other-package", Cards = [OtherCard], RequiresSpellbookEvidence = false }]
                        : [required]
                },
                Authorization = spec.Authorization with
                {
                    Mode = mode,
                    Budget = spec.Authorization.Budget with
                    {
                        Limits = spec.Authorization.Budget.Limits with { Observations = budget }
                    },
                    Providers = permission
                        ? [Permission(AgentProvider.Spellbook), Permission(AgentProvider.Scryfall)]
                        : []
                }
            };
            var names = entries.ToDictionary(entry => entry.CardId, entry => entry.CardId.ToString("D"));
            var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
                names.Where(entry => nameProblem != Reason.CardNameMissing || entry.Key != Card.CardId)
                    .ToDictionary(entry => entry.Key, entry => new AgentRunCatalogCard
                    {
                        Name = nameProblem == Reason.CardNameDuplicate && entry.Key == Card.CardId
                            ? names[OtherCard.CardId] : entry.Value
                    }));
            _store = new AgentRunStore(_root, new Probe(), new Clock());
            Require(_store.Create(_spec, initial, [JsonSerializer.SerializeToElement(catalog, AgentRunStore.JsonOptions)]));
            // Why: These tests seed the committed evaluation and exercise only package planning.
            _workflow = new AgentRevisionWorkflow(_store, null!, names);
            var reservation = Require(_store.Reserve(RunId, AgentOperation.Preview));
            var baseline = new AgentEvaluationRevision
            {
                Revision = initial,
                Validation = new() { Status = AgentDeckValidationStatus.Pass, TotalCardCount = 3, Failures = [], Unknowns = [] }
            };
            Preview = Require(_store.SaveRevisionPreview(RunId, new()
            {
                Id = "package-preview",
                Changes = new() { BaseRevisionId = initial.RevisionId },
                Baseline = baseline,
                Candidate = baseline with
                {
                    Revision = initial with
                    {
                        RevisionId = Guid.NewGuid(),
                        BaseRevisionId = initial.RevisionId,
                        DeckHash = "candidate",
                        Entries = cards ?? entries
                    }
                },
                Evaluation = new()
                {
                    Decision = AgentEvaluationDecision.Accepted,
                    Reason = "Fixture evaluation.",
                    Gates = gate is { } status ? [new AgentEvaluationGate
                    {
                        Status = status,
                        ValidationReason = missingPackageWithoutEvidence
                            ? AgentDeckValidationReason.RequiredPackage
                            : AgentDeckValidationReason.CopyLimit,
                        Reason = "Fixture gate."
                    }] : []
                }
            }, reservation.ReservationId));
        }

        internal AgentRevisionPreview Preview { get; }

        internal AgentPackageCheckPlan Plan() => Require(_workflow.PlanPackageCheck(RunId, Preview.Id));

        internal Guid Observe(PackageStatus status, bool invalid = false, Reason? failure = null, bool pin = false)
        {
            var candidate = Preview.Candidate.Revision;
            // Why: E2c owns candidate reservation. Seed its persisted completion shape with the generic reserve.
            var reservation = Require(_store.Reserve(RunId, AgentOperation.Observe));
            var proof = Proof(status);
            var evidence = new AgentEvidence<JsonElement>
            {
                EvidenceId = reservation.ReservationId,
                DeckRevisionId = candidate.RevisionId,
                IntentRevisionId = candidate.IntentRevisionId,
                DeckHash = candidate.DeckHash,
                Provider = AgentProvider.Spellbook,
                Tool = "spellbook",
                Settings = _spec.ToolSettings,
                ParameterHash = "parameters",
                ObservedAt = Now,
                Fingerprint = new() { Source = "local", LocalVersion = "fixture" },
                Status = failure switch
                {
                    Reason.DeadlineDuringCall => AgentEvidenceStatus.BudgetExpired,
                    null => AgentEvidenceStatus.Available,
                    _ => AgentEvidenceStatus.Unavailable
                },
                Diagnostic = failure == Reason.NestedRequestLimit ? "Provider request cap exceeded." : null,
                Completeness = AgentEvidenceCompleteness.Complete,
                Freshness = AgentEvidenceFreshness.Fresh,
                Result = JsonSerializer.SerializeToElement(new { }),
                ComboInventory = failure is null ? new() { Proof = invalid ? proof with { ProofHash = "invalid" } : proof } : null
            };
            Require(_store.Complete(RunId, reservation.ReservationId,
                failure is null ? AgentReservationStatus.Succeeded : AgentReservationStatus.Failed, evidence, null, null));
            if (pin)
            {
                Require(_store.SaveRevisionPreview(RunId, Preview with
                {
                    Candidate = Preview.Candidate with
                    {
                        PackageEvidence = AgentPackageEvidence.FromObservation(evidence, evidence.ComboInventory!)
                    }
                }, null));
            }

            return reservation.ReservationId;
        }

        internal void AdvanceBase()
        {
            var baseline = Preview.Baseline.Revision;
            Require(_store.Apply(RunId, baseline.RevisionId, baseline with
            {
                RevisionId = Guid.NewGuid(),
                BaseRevisionId = baseline.RevisionId,
                DeckHash = "next"
            }));
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private static AgentProviderPermission Permission(AgentProvider provider) =>
            new() { Provider = provider, AllowedData = [AgentProviderData.CardName] };

        private static T Require<T>(AgentRunStoreResult<T> result) where T : class
        {
            Assert.True(result.Error is null, $"{result.Error}: {result.Diagnostic}");
            return Assert.IsType<T>(result.Value);
        }

        private sealed class Probe : IAgentRunRootProbe
        {
            public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
        }

        private sealed class Clock : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
