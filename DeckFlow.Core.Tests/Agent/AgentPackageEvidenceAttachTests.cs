using DeckFlow.Core.Agent;
using Xunit;
using Answer = DeckFlow.Core.Agent.AgentPackageEvidenceSelectionResult.Answer;
using Reason = DeckFlow.Core.Agent.AgentPackageVerificationReason;
using Scan = DeckFlow.Core.Agent.AgentSpellbookScan;
using SlotState = DeckFlow.Core.Agent.AgentPackageEvidenceSelectionResult.SlotState;
using Status = DeckFlow.Core.Agent.AgentSpellbookPackageStatus;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentPackageEvidenceAttachTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly AgentCardQuantity Card = new() { CardId = Id(1), Quantity = 1 };
    private static readonly AgentDeckRevision Candidate = new()
    {
        RevisionId = Id(2),
        IntentRevisionId = Id(3),
        DeckHash = "candidate",
        Entries = [Card]
    };

    [Fact]
    public void Select_IncompleteScanWitnessesEveryPackage_Verifies()
    {
        var evidence = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed), Row("second", Status.Witnessed));
        var result = Select(Request(Package("first"), Package("second")), null, evidence);

        Assert.Same(evidence, result.Selected);
        Assert.Equal<Answer?>(Answer.Verifying, result.SelectedAnswer);
    }

    /// <summary>An incomplete scan with a missing listing cannot settle the package check.</summary>
    [Fact]
    public void Select_IncompleteScanWithWitnessAndNotListed_DoesNotSettle()
    {
        var evidence = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed), Row("second", Status.NotListed));
        var request = Request(Package("first"), Package("second"));

        Assert.True(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        var result = Select(request, null, evidence);
        Assert.Null(result.Selected);
        Assert.Null(result.SelectedAnswer);
    }

    /// <summary>An incomplete scan that witnesses only one of two packages leaves the check incomplete.</summary>
    [Fact]
    public void Select_LatestIncompleteScanWithWitnessAndUnknown_ReportsScanIncomplete()
    {
        var evidence = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed), Row("second", Status.Unknown));
        var request = Request(Package("first"), Package("second"));

        AssertLatestIncomplete(request, evidence, Reason.ScanIncomplete);
    }

    [Fact]
    public void Select_WitnessesSplitAcrossIncompleteObservations_SelectsNothing()
    {
        var first = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed), Row("second", Status.Unknown));
        var second = Evidence(2, Scan.Incomplete, Row("first", Status.Unknown), Row("second", Status.Witnessed));
        var request = Request(Package("first"), Package("second"));

        Assert.Null(Select(request, null, first).Selected);
        var result = Select(request, null, first, second);
        Assert.Null(result.Selected);
        Assert.False(result.HasConflict);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("provider")]
    [InlineData("settings")]
    [InlineData("hash")]
    [InlineData("revision")]
    [InlineData("intent")]
    public void IsAttachable_RejectsInvalidEnvelopeWithIntactProof(string field)
    {
        var request = Request(Package("first"));
        var evidence = Evidence(1, Scan.Complete, Row("first", Status.Witnessed));
        var invalid = field switch
        {
            "stale" => evidence with { Freshness = AgentEvidenceFreshness.Stale },
            "provider" => evidence with { Provider = AgentProvider.Local },
            "settings" => evidence with { Settings = evidence.Settings with { Seed = 18 } },
            "hash" => evidence with { DeckHash = "other" },
            "revision" => evidence with { DeckRevisionId = Id(4) },
            "intent" => evidence with { IntentRevisionId = Id(4) },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };

        Assert.True(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        Assert.True(AgentSpellbookProof.IsEligibleForAttach(invalid));
        Assert.False(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, invalid));
    }

    [Theory]
    [InlineData(Status.Witnessed)]
    [InlineData(Status.NotListed)]
    [InlineData((object?)null)]
    public void Select_EditedPin_FallsBackToStoredEvidence(Status? fallbackStatus)
    {
        var pin = Evidence(1, Scan.Complete, Row("first", Status.Witnessed));
        var inventory = pin.Result!;
        pin = pin with { Result = inventory with { Proof = inventory.Proof! with { RequestHash = "edited" } } };
        var fallback = fallbackStatus is { } status ? Evidence(2, Scan.Complete, Row("first", status)) : null;

        var result = Select(Request(Package("first")), pin, fallback is null ? [] : [fallback]);

        Assert.False(AgentSpellbookProof.IsEligibleForAttach(pin));
        Assert.Equal(SlotState.Invalid, result.SlotStatus);
        Assert.False(result.IsPin);
        Assert.Same(fallback, result.Selected);
        Answer? expected = fallbackStatus switch
        {
            Status.Witnessed => Answer.Verifying,
            Status.NotListed => Answer.Settled,
            _ => null
        };
        Assert.Equal(expected, result.SelectedAnswer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Select_WitnessAndUnknown_SelectsWitness(bool reverse)
    {
        var witnessed = Evidence(2, Scan.Incomplete, Row("first", Status.Witnessed));
        var unknown = Evidence(1, Scan.Incomplete, Row("first", Status.Unknown));

        var result = Select(Request(Package("first")), null, reverse ? [witnessed, unknown] : [unknown, witnessed]);

        Assert.Same(witnessed, result.Selected);
        Assert.False(result.HasConflict);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void Select_WitnessAndNotListed_ConflictsEvenIfCallerNamesEvidence(bool reverse, int requestedId)
    {
        var witnessed = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed));
        var notListed = Evidence(2, Scan.Complete, Row("first", Status.NotListed));
        var observations = reverse ? new[] { notListed, witnessed } : new[] { witnessed, notListed };

        var result = Select(Request(Package("first")), null, observations);

        Assert.True(result.HasConflict);
        Assert.Null(result.Selected);
        // Why: Attach callers require an exact match after selecting from all observations.
        Assert.False(result.Selected?.EvidenceId == Id(requestedId));
    }

    [Fact]
    public void Select_ContradictingObservation_KeepsPinWithDiagnostic()
    {
        var pin = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed));
        var notListed = Evidence(2, Scan.Complete, Row("first", Status.NotListed));
        var unknown = Evidence(3, Scan.Incomplete, Row("first", Status.Unknown));

        var result = Select(Request(Package("first")), pin, notListed, unknown);

        Assert.Same(pin, result.Selected);
        Assert.True(result.IsPin);
        Assert.False(result.HasConflict);
        Assert.Equal(notListed.EvidenceId, Assert.Single(result.DisagreeingEvidenceIds));
    }

    [Fact]
    public void Select_SeveralVerifyingObservations_UsesLowestEvidenceId()
    {
        var high = Evidence(2, Scan.Complete, Row("first", Status.Witnessed));
        var low = Evidence(1, Scan.Incomplete, Row("first", Status.Witnessed));

        var result = Select(Request(Package("first")), null, high, low);

        Assert.Same(low, result.Selected);
    }

    [Fact]
    public void Select_ProoflessEvidence_IsOnlyLegacyInSlot()
    {
        var request = Request(Package("first"));
        var evidence = Evidence(1, Scan.Complete, Row("first", Status.Witnessed)) with { Result = new() };

        Assert.False(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        var result = Select(request, evidence, evidence);
        Assert.Equal(SlotState.Legacy, result.SlotStatus);
        Assert.False(result.IsPin);
        Assert.Null(result.Selected);
    }

    /// <summary>A successful observation outside the evidence window is ineligible and cannot answer the check.</summary>
    [Fact]
    public void IsAttachable_LatestObservationOutsideEvidenceWindow_ReportsEvidenceNotUsable()
    {
        var request = Request(Package("first"));
        var evidence = Evidence(1, Scan.Complete, Row("first", Status.Witnessed)) with
        {
            ObservedAt = ObservedAt.AddMinutes(-2)
        };

        Assert.True(AgentSpellbookProof.IsEligibleForAttach(evidence));
        Assert.False(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        AssertLatestIncomplete(request, evidence, Reason.EvidenceNotUsable);
    }

    /// <summary>A hash-valid CardsNotInDeck row cannot be attached or answer the check.</summary>
    [Fact]
    public void IsAttachable_CardsNotInDeckWithValidProofHash_RejectsEvidence()
    {
        var row = Row("first", Status.Unsupported) with { Reason = AgentSpellbookPackageReason.CardsNotInDeck };
        var evidence = Evidence(1, Scan.Complete, row);
        var request = Request(Package("first"));

        Assert.True(AgentSpellbookProof.IsEligibleForAttach(evidence));
        Assert.False(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        AssertLatestIncomplete(request, evidence, Reason.EvidenceNotUsable);
    }

    [Theory]
    [InlineData(Scan.Complete)]
    [InlineData(Scan.Incomplete)]
    public void Select_UnknownPackage_IsAttachableButCannotBeSelectedOrPinned(Scan scan)
    {
        var evidence = Evidence(1, scan, Row("first", Status.Unknown));
        var request = Request(Package("first"));

        Assert.True(AgentPackageEvidenceSelection.IsAttachable(request, Candidate, evidence));
        Assert.Null(Select(request, null, evidence).Selected);
        var result = Select(request, evidence);
        Assert.Equal(SlotState.Invalid, result.SlotStatus);
        Assert.False(result.IsPin);
        Assert.Null(result.Selected);
    }

    [Theory]
    [InlineData(Status.Witnessed, true)]
    [InlineData(Status.NotListed, false)]
    public void Select_UnsupportedPackage_DoesNotPreventAnswer(Status status, bool quantity)
    {
        var unsupported = quantity
            ? Package("second") with { Cards = [Card with { Quantity = 2 }] }
            : Package("second") with { RequiredConditions = ["required"] };
        var unsupportedRow = Row("second", Status.Unsupported) with
        {
            Reason = quantity ? AgentSpellbookPackageReason.QuantityAboveOne
                : AgentSpellbookPackageReason.RequiredConditionsPresent
        };
        var evidence = Evidence(1, Scan.Complete, Row("first", status), unsupportedRow);

        var result = Select(Request(Package("first"), unsupported), null, evidence);

        Assert.Same(evidence, result.Selected);
        Assert.Equal<Answer?>(status == Status.Witnessed ? Answer.Verifying : Answer.Settled, result.SelectedAnswer);
    }

    [Theory]
    [InlineData(Status.NotListed)]
    [InlineData(Status.Witnessed)]
    public void Select_SupportedPackageWithoutEvidenceRequirement_DoesNotNeedProofRow(Status status)
    {
        var evidence = Evidence(1, Scan.Complete, Row("first", status));
        var noEvidence = Package("second") with { RequiresSpellbookEvidence = false };

        var result = Select(Request(Package("first"), noEvidence), null, evidence);

        Assert.Same(evidence, result.Selected);
        Assert.Equal<Answer?>(status == Status.Witnessed ? Answer.Verifying : Answer.Settled, result.SelectedAnswer);
    }

    private static void AssertLatestIncomplete(
        AgentEvaluationRequest request, AgentEvidence<AgentComboInventory> evidence, Reason reason)
    {
        var selection = Select(request, null, evidence);
        Assert.Null(selection.Selected);
        var latest = new AgentPackageVerificationPolicy.Attempt(evidence,
            EvidenceDiagnostic: AgentEvaluationEvidence.Check(request, Candidate, evidence, allowPartial: true));
        var verification = AgentPackageVerificationPolicy.Derive(new(), selection, latest);

        Assert.Equal(AgentPackageVerificationStatus.Incomplete, verification.Status);
        Assert.Equal(reason, verification.Reason);
    }

    private static AgentPackageEvidenceSelectionResult Select(
        AgentEvaluationRequest request, AgentEvidence<AgentComboInventory>? slot,
        params AgentEvidence<AgentComboInventory>[] observations) =>
        AgentPackageEvidenceSelection.Select(request, Candidate, slot, observations);

    private static AgentEvaluationRequest Request(params AgentRequiredPackage[] packages) => new()
    {
        Spec = new()
        {
            Constraints = new() { RequiredPackages = packages },
            ToolSettings = new() { Seed = 17 }
        },
        Baseline = new()
        {
            Revision = Candidate,
            Validation = new()
            {
                Status = AgentDeckValidationStatus.Pass,
                TotalCardCount = 1,
                Failures = [],
                Unknowns = []
            }
        },
        EvidenceWindowStart = ObservedAt.AddMinutes(-1),
        EvidenceWindowEnd = ObservedAt.AddMinutes(1)
    };

    private static AgentRequiredPackage Package(string id) =>
        new() { Id = id, Cards = [Card], RequiresSpellbookEvidence = true };

    private static AgentSpellbookPackageResult Row(string id, Status status) => new()
    {
        PackageId = id,
        Status = status,
        Witnesses = status == Status.Witnessed ? [new AgentComboPath { Id = id }] : []
    };

    private static AgentEvidence<AgentComboInventory> Evidence(int id, Scan scan, params AgentSpellbookPackageResult[] rows)
    {
        var proof = new AgentSpellbookProof
        {
            Coverage = AgentSpellbookCoverage.Exact,
            RequestHash = "request",
            Scan = scan,
            PackageResults = rows
        };
        return new()
        {
            EvidenceId = Id(id),
            Provider = AgentProvider.Spellbook,
            Tool = "spellbook",
            DeckRevisionId = Candidate.RevisionId,
            IntentRevisionId = Candidate.IntentRevisionId,
            DeckHash = Candidate.DeckHash,
            ParameterHash = "parameters",
            Settings = new() { Seed = 17 },
            ObservedAt = ObservedAt,
            Fingerprint = new() { Source = "fixture", LocalVersion = "1" },
            Status = scan == Scan.Complete ? AgentEvidenceStatus.Available : AgentEvidenceStatus.Partial,
            Completeness = scan == Scan.Complete ? AgentEvidenceCompleteness.Complete : AgentEvidenceCompleteness.Partial,
            Freshness = AgentEvidenceFreshness.Fresh,
            Result = new() { Proof = proof with { ProofHash = proof.ComputeHash() } }
        };
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);
}
