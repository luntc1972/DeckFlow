using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentProposalRound
{
    internal static (HashSet<AgentPreviewId> PreviewIds, Dictionary<AgentPreviewId, string?> SupersededByLabels,
        AgentLastDecision? LastDecision) Build(
        IReadOnlyList<AgentProposalSource> sources, AgentMode mode, Guid current, Func<Guid, string> label)
    {
        var undecided = sources.Where(source =>
            source.Status is AgentStoredProposalStatus.Pending or AgentStoredProposalStatus.Superseded).ToArray();
        // Stored sources arrive oldest first. A locally applied source without a record represents a just-completed apply.
        var applied = sources.Reverse().Where(source => source.Status == AgentStoredProposalStatus.Applied)
            .OrderByDescending(source => source.Decision is null).ThenByDescending(source => source.Decision?.RecordedAt).ToArray();
        var roundBase = sources.Any(source => source.Preview.BaseRevisionId == current) ? current
            : applied.FirstOrDefault()?.Preview.BaseRevisionId ?? undecided.LastOrDefault()?.Preview.BaseRevisionId;
        var previewIds = undecided.Where(source => source.Preview.BaseRevisionId == roundBase)
            .Select(source => source.Preview.PreviewId).ToHashSet();

        var supersededBy = new Dictionary<AgentPreviewId, string?>();
        foreach (var source in undecided.Where(source => source.Status == AgentStoredProposalStatus.Superseded))
        {
            var baseId = source.Preview.BaseRevisionId;
            supersededBy[source.Preview.PreviewId] = mode == AgentMode.Analyze || baseId == current ? null
                : label(applied.FirstOrDefault(sibling => sibling.Preview.BaseRevisionId == baseId)?.Preview.CandidateRevisionId ?? current);
        }

        var last = sources.Select(source => (Source: source, Outcome: DecisionOutcome(source)))
            .Where(entry => entry.Outcome is not null)
            .OrderByDescending(entry => entry.Source.Decision!.RecordedAt).FirstOrDefault();
        if (last.Outcome is not { } outcome)
        {
            return (previewIds, supersededBy, null);
        }

        var decided = last.Source;
        var decision = decided.Decision!;
        return (previewIds, supersededBy, new AgentLastDecision(outcome, decision.RecordedAt, decision.Rationale,
            AgentProposalViewMapper.MapChanges(decided.Changes.Adds, decided.CardNames),
            AgentProposalViewMapper.MapChanges(decided.Changes.Removes, decided.CardNames),
            outcome == AgentProposalDecisionOutcome.Accepted ? label(decided.Preview.CandidateRevisionId) : null));
    }

    internal static AgentProposalDecisionOutcome? DecisionOutcome(AgentProposalSource source)
    {
        if (source.Status == AgentStoredProposalStatus.Applied && source.Decision?.Operation == AgentOperation.Apply)
        {
            return AgentProposalDecisionOutcome.Accepted;
        }

        if (source.Status != AgentStoredProposalStatus.Rejected || source.Decision is not { Operation: AgentOperation.Reject } decision)
        {
            return null;
        }

        if (decision.RefusalCode is not null)
        {
            return AgentProposalDecisionOutcome.RefusedByStore;
        }

        return decision.Rationale is { } reason
            && (reason is "The preview's base is no longer the current revision."
                or "Apply failed with DeadlineExpired."
                or "Apply failed with BudgetExhausted."
                or "Apply failed with InvalidRunInput."
                || reason == source.Preview.Evaluation.Reason)
            ? AgentProposalDecisionOutcome.RejectedUnknownOrigin
            : AgentProposalDecisionOutcome.RejectedByOwner;
    }
}
