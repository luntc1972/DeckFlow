using Reason = DeckFlow.Core.Agent.AgentPackageVerificationReason;
using Status = DeckFlow.Core.Agent.AgentPackageVerificationStatus;

namespace DeckFlow.Core.Agent;

internal static class AgentPackageVerificationPolicy
{
    internal sealed record Facts(
        bool NotRequired = false,
        bool Deferred = false,
        bool AllUnsupported = false,
        Reason? UnsupportedReason = null,
        bool PackageCardsMissing = false,
        bool BaseNotCurrent = false,
        Reason? ObservationBlocker = null);

    internal sealed record Attempt(
        AgentEvidence<AgentComboInventory>? Evidence = null,
        Reason? Failure = null,
        string? EvidenceDiagnostic = null);

    internal static AgentPackageVerification Derive(
        Facts facts, AgentPackageEvidenceSelectionResult? selection = null, Attempt? latest = null)
    {
        // Why: Earlier facts override stored evidence and attempts in the published precedence order.
        return (facts, selection, latest) switch
        {
            ({ NotRequired: true }, _, _) => new(Status.NotRequired, "No package check is required."),
            ({ Deferred: true }, _, _) => new(Status.Deferred, "The Build candidate is incomplete."),
            ({ AllUnsupported: true }, _, _) => Unsupported(facts.UnsupportedReason),
            ({ PackageCardsMissing: true }, _, _) => NotAttempted(Reason.PackageCardsMissing),
            (_, { IsPin: true } pinned, _) => Selected(facts, pinned),
            ({ BaseNotCurrent: true }, _, _) => NotAttempted(Reason.BaseNotCurrent),
            (_, { HasConflict: true }, _) => new(Status.Incomplete, "Stored Spellbook observations disagree.", Reason.Conflict),
            (_, { Selected: not null } selected, _) => Selected(facts, selected),
            (_, _, { Failure: null } succeeded) => Incomplete(succeeded),
            (_, _, { Failure: { } failure }) => new(Status.Failed, failure switch
            {
                Reason.NestedRequestLimit => "The observation exceeded the provider request cap.",
                Reason.DeadlineDuringCall => "The observation reached the run deadline.",
                _ => "The Spellbook observation failed."
            }, failure),
            _ => NotAttempted(facts.ObservationBlocker)
        };
    }

    private static AgentPackageVerification Selected(Facts facts, AgentPackageEvidenceSelectionResult selection)
    {
        var result = selection.SelectedAnswer == AgentPackageEvidenceSelectionResult.Answer.Settled
            ? new AgentPackageVerification(Status.NotListed, "A required package was not listed in the completed scan.")
            : facts.UnsupportedReason is { } reason
                ? Unsupported(reason)
                : new(Status.Verified, "Spellbook evidence witnesses every required package.");
        return selection.IsPin && selection.DisagreeingEvidenceIds.Count > 0
            ? result with { Diagnostic = result.Diagnostic + " Other stored observations disagree with the pinned answer." }
            : result;
    }

    private static AgentPackageVerification Unsupported(Reason? reason) =>
        new(Status.Unsupported, reason == Reason.QuantityAboveOne
            ? "A required package specifies multiple copies of a card."
            : "A required package specifies required conditions.", reason);

    private static AgentPackageVerification Incomplete(Attempt latest) => latest.Evidence?.Result?.Proof switch
    {
        { Coverage: not AgentSpellbookCoverage.Exact } proof =>
            new(Status.Incomplete, "Spellbook coverage is not exact.", Reason.CoverageNotExact, proof.CoverageReason),
        { Scan: not AgentSpellbookScan.Complete } proof =>
            new(Status.Incomplete, "The Spellbook scan is incomplete.", Reason.ScanIncomplete, ScanReasons: proof.ScanReasons),
        _ => new(Status.Incomplete, latest.EvidenceDiagnostic ?? "The stored evidence cannot answer the package check.",
            Reason.EvidenceNotUsable)
    };

    internal static AgentPackageVerification UnrecordedObservation(AgentErrorCode error, bool charged) =>
        charged
            ? new(Status.Failed, error.ToString(), Reason.ObservationNotRecorded)
            : new(Status.NotAttempted, error.ToString(), Reason.ObservationRefused);

    private static AgentPackageVerification NotAttempted(Reason? reason) => new(Status.NotAttempted, reason switch
    {
        Reason.PackageCardsMissing => "A required package's cards do not match the sealed quantities or zones.",
        Reason.BaseNotCurrent => "The preview base is no longer current.",
        Reason.OtherGateFailed => "Another gate failed or the run mode does not permit the package check.",
        Reason.CardNameMissing => "A candidate card has no committed catalog name.",
        Reason.CardNameDuplicate => "Distinct candidate cards share a committed catalog name.",
        Reason.NoSpellbookPermission => "The run does not authorize Spellbook observation.",
        Reason.NoObservationBudget => "The run has no Observation remaining.",
        _ => "No Spellbook observation has been attempted."
    }, reason);
}
