namespace DeckFlow.Core.Agent;

internal sealed record AgentPackageEvidenceSelectionResult(
    AgentEvidence<AgentComboInventory>? Selected,
    AgentPackageEvidenceSelectionResult.Answer? SelectedAnswer,
    AgentPackageEvidenceSelectionResult.SlotState SlotStatus,
    bool HasConflict,
    IReadOnlyList<Guid> DisagreeingEvidenceIds)
{
    internal bool IsPin => SlotStatus == SlotState.ValidPin;

    internal enum Answer
    {
        Verifying,
        Settled
    }

    internal enum SlotState
    {
        Empty,
        Legacy,
        Invalid,
        ValidPin
    }
}
