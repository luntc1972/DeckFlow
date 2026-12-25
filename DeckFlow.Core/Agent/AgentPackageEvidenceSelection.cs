namespace DeckFlow.Core.Agent;

internal static class AgentPackageEvidenceSelection
{
    internal static bool IsAttachable(
        AgentEvaluationRequest request, AgentDeckRevision candidate, AgentEvidence<AgentComboInventory> evidence) =>
        IsReadable(request, candidate, evidence)
        && !evidence.Result!.Proof!.PackageResults.Any(row => row is
        {
            Status: AgentSpellbookPackageStatus.Unsupported,
            Reason: AgentSpellbookPackageReason.CardsNotInDeck
        });

    internal static bool IsReadable(
        AgentEvaluationRequest request, AgentDeckRevision candidate, AgentEvidence<AgentComboInventory> evidence) =>
        AgentEvaluationGates.IsUsablePackageEvidence(request, candidate, evidence)
        && AgentSpellbookProof.IsEligibleForAttach(evidence);

    internal static AgentPackageEvidenceSelectionResult Select(
        AgentEvaluationRequest request,
        AgentDeckRevision candidate,
        AgentEvidence<AgentComboInventory>? slotEvidence,
        IReadOnlyList<AgentEvidence<AgentComboInventory>> observations)
    {
        var supported = request.Spec.Constraints.RequiredPackages
            .Where(package => package.RequiresSpellbookEvidence
                && AgentComboInventory.GetUnsupportedPackageReason(package) is null).ToArray();
        var attachable = observations.Where(evidence => IsAttachable(request, candidate, evidence)).ToArray();
        var slotStatus = AgentPackageEvidenceSelectionResult.SlotState.Empty;
        if (slotEvidence is not null)
        {
            slotStatus = slotEvidence.Result?.Proof is null
                ? AgentPackageEvidenceSelectionResult.SlotState.Legacy
                : AgentPackageEvidenceSelectionResult.SlotState.Invalid;

            if (slotEvidence.Result?.Proof is { } pinProof
                && IsAttachable(request, candidate, slotEvidence)
                && Classify(pinProof, supported) is { } pinAnswer)
            {
                var disagreeingIds = attachable.Where(evidence => Disagrees(pinProof, evidence.Result!.Proof!, supported))
                    .Select(evidence => evidence.EvidenceId).Distinct().OrderBy(id => id).ToArray();
                return new(slotEvidence, pinAnswer, AgentPackageEvidenceSelectionResult.SlotState.ValidPin,
                    HasConflict: false, DisagreeingEvidenceIds: disagreeingIds);
            }
        }

        // Why: Even an observation with no selectable answer can contradict another observation.
        for (int i = 0; i < attachable.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                if (Disagrees(attachable[i].Result!.Proof!, attachable[j].Result!.Proof!, supported))
                {
                    return new(null, null, slotStatus, HasConflict: true, DisagreeingEvidenceIds: []);
                }
            }
        }

        AgentEvidence<AgentComboInventory>? settled = null;
        foreach (var evidence in attachable.OrderBy(evidence => evidence.EvidenceId))
        {
            var answer = Classify(evidence.Result!.Proof!, supported);
            if (answer == AgentPackageEvidenceSelectionResult.Answer.Verifying)
            {
                return new(evidence, answer, slotStatus, HasConflict: false, DisagreeingEvidenceIds: []);
            }

            if (answer == AgentPackageEvidenceSelectionResult.Answer.Settled)
            {
                settled ??= evidence;
            }
        }

        return new(settled, settled is null ? null : AgentPackageEvidenceSelectionResult.Answer.Settled,
            slotStatus, HasConflict: false, DisagreeingEvidenceIds: []);
    }

    private static AgentPackageEvidenceSelectionResult.Answer? Classify(
        AgentSpellbookProof proof, IReadOnlyList<AgentRequiredPackage> supported)
    {
        if (supported.All(package => HasStatus(proof, package, AgentSpellbookPackageStatus.Witnessed)))
        {
            return AgentPackageEvidenceSelectionResult.Answer.Verifying;
        }

        if (proof.Scan == AgentSpellbookScan.Complete
            && supported.All(package => HasStatus(proof, package, AgentSpellbookPackageStatus.Witnessed)
                || HasStatus(proof, package, AgentSpellbookPackageStatus.NotListed))
            && supported.Any(package => HasStatus(proof, package, AgentSpellbookPackageStatus.NotListed)))
        {
            return AgentPackageEvidenceSelectionResult.Answer.Settled;
        }

        return null;
    }

    private static bool Disagrees(
        AgentSpellbookProof left, AgentSpellbookProof right, IReadOnlyList<AgentRequiredPackage> supported) =>
        supported.Any(package =>
            (HasStatus(left, package, AgentSpellbookPackageStatus.Witnessed)
                && HasStatus(right, package, AgentSpellbookPackageStatus.NotListed))
            || (HasStatus(left, package, AgentSpellbookPackageStatus.NotListed)
                && HasStatus(right, package, AgentSpellbookPackageStatus.Witnessed)));

    private static bool HasStatus(
        AgentSpellbookProof proof, AgentRequiredPackage package, AgentSpellbookPackageStatus status) =>
        proof.PackageResults.Any(row => row.PackageId == package.Id && row.Status == status);
}
