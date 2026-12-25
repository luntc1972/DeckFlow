namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    /// <summary>Restores an ancestor under user authority or evaluates and charges a model rollback.</summary>
    public AgentRunStoreResult<AgentRevisionRollback> Rollback(
        string runId, Guid expectedCurrentRevisionId, Guid targetRevisionId,
        AgentRollbackAuthorization? authorization = null, AgentRevisionEvidence? currentEvidence = null,
        AgentRevisionEvidence? targetEvidence = null)
    {
        if (authorization is not null && (authorization.AuthorizedBy != AgentAuthority.User
            || authorization.RunId == Guid.Empty || !Guid.TryParseExact(runId, "D", out var id) || authorization.RunId != id
            || authorization.TargetRevisionId != targetRevisionId || targetRevisionId == Guid.Empty))
        {
            return Fail<AgentRevisionRollback>(AgentErrorCode.UserAuthorizationRequired,
                "Rollback authorization must identify the user, this run and the exact target revision.");
        }

        return _store.RestoreAncestor(runId, expectedCurrentRevisionId, targetRevisionId, authorization is not null,
            (state, current, target, packages) =>
        {
            var restored = AssessRevision(state, target,
                (targetEvidence ?? new AgentRevisionEvidence()) with { Packages = targetEvidence?.Packages ?? packages });
            if (authorization is not null)
            {
                return AgentEvaluationPolicy.Evaluate(EvaluationRequest(state, restored));
            }

            var parent = AssessRevision(state, current, currentEvidence);
            if (state.RunSpec.IsRemovalsOnly() && target.Entries.Any(card => card.Quantity > current.Entries
                .Where(existing => existing.CardId == card.CardId && existing.Zone == card.Zone)
                .Sum(existing => (long)existing.Quantity)))
            {
                restored = AddFailure(restored, new AgentDeckValidationIssue
                {
                    Reason = AgentDeckValidationReason.Pool,
                    Detail = "This pool permits only removals from the current revision."
                });
            }

            var (conformed, progress) = state.RunSpec.Mode == AgentMode.Build
                ? (restored, false) : CheckConform(parent, restored);
            return AgentEvaluationPolicy.Evaluate(EvaluationRequest(state, parent, conformed) with
            {
                ConformProgress = progress,
                IsModelRollback = true
            });
        }, selectTargetEvidence: targetEvidence?.Packages is null);
    }
}
