using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentProposalViewMapper
{
    private static AgentDisplayStatus GoalStatus(AgentGoalEvaluation goal) => goal switch
    {
        { MeetsBounds: false } or { Status: AgentGoalEvaluationStatus.RegressionBeyondTolerance } => AgentDisplayStatus.Fail,
        { Measurement.Status: AgentEvidenceStatus.Partial } => AgentDisplayStatus.Provisional,
        { Measurement.Status: AgentEvidenceStatus.NoData } => AgentDisplayStatus.NoData,
        { Measurement.Status: AgentEvidenceStatus.Unavailable } => AgentDisplayStatus.Unavailable,
        { Status: AgentGoalEvaluationStatus.Assessed } => AgentDisplayStatus.Assessed,
        { MeetsBounds: true, Measurement.Status: AgentEvidenceStatus.Available } => goal.Status switch
        {
            AgentGoalEvaluationStatus.Improved or AgentGoalEvaluationStatus.ToleratedRegression => AgentDisplayStatus.Pass,
            AgentGoalEvaluationStatus.Neutral => goal.Goal.Floor.HasValue || goal.Goal.Ceiling.HasValue
                || goal.Goal.Direction == AgentGoalDirection.Maintain
                    ? AgentDisplayStatus.Pass : AgentDisplayStatus.NoMeasuredImprovement,
            _ => AgentDisplayStatus.Unknown
        },
        _ => AgentDisplayStatus.Unknown
    };

    // Why: Diagnostic is an inherited violation on a non-final revision. Not applicable describes an
    // observation tool that did not run, and only an observation result can mark evidence provisional.
    internal static AgentEvaluationRow MapGate(AgentEvaluationGate gate) =>
        new(gate.Reason, gate.Status switch
        {
            AgentEvaluationGateStatus.Passed => AgentDisplayStatus.Pass,
            AgentEvaluationGateStatus.Failed => AgentDisplayStatus.Fail,
            AgentEvaluationGateStatus.Diagnostic => AgentDisplayStatus.Inherited,
            _ => AgentDisplayStatus.Unknown
        }, null, null, default);

    internal static AgentEvaluationRow MapGoal(AgentGoalEvaluation goal) =>
        new(AgentDisplayText.Format(goal.Goal.Kind), GoalStatus(goal), FormatGoalValue(goal.Measurement?.Before),
            FormatGoalValue(goal.Measurement?.After), goal.Goal.Unit)
        { Detail = goal.Reason };

    internal static IEnumerable<AgentEvaluationGate> EvaluationGates(IReadOnlyList<AgentEvaluationGate>? gates) =>
        (gates ?? []).OfType<AgentEvaluationGate>();

    internal static IEnumerable<AgentGoalEvaluation> EvaluationGoals(IReadOnlyList<AgentGoalEvaluation>? goals) =>
        (goals ?? []).OfType<AgentGoalEvaluation>().Where(goal => goal.Goal is not null);

    internal static string? FormatGoalValue(decimal? value) => value?.ToString("0.##");

    internal static AgentWorkbenchProposal MapProposal(AgentProposalSource source, Guid current, Func<Guid, string> label)
    {
        var proposal = source.Preview;
        var evaluation = proposal.Evaluation;
        var goals = EvaluationGoals(evaluation.Goals).ToArray();
        var measuredGoals = goals.Where(goal => goal.Goal.Kind != AgentGoalKind.StrategicAssessment).ToArray();
        var before = measuredGoals.Select(AgentEvaluationPolicy.WasReportedMetBefore).ToArray();
        var outcome = AgentProposalRound.DecisionOutcome(source);
        var decision = outcome is null ? null : source.Decision;
        var evaluationGates = EvaluationGates(evaluation.Gates).ToArray();
        var tradeOffs = EvaluationGoals(evaluation.TradeOffs).ToArray();
        var hasCompleteEvaluation = tradeOffs.Length == evaluation.TradeOffs?.Count
            && evaluationGates.Length == evaluation.Gates?.Count
            && goals.Length == evaluation.Goals?.Count && goals.All(goal => goal.EvidenceIds is not null);
        var canAccept = hasCompleteEvaluation && AgentProposalAcceptance.CanAccept(evaluation, proposal.BaseRevisionId == current).Allowed;
        var gates = evaluationGates.Select(MapGate).ToArray();
        var gateStatus = !hasCompleteEvaluation ? AgentDisplayStatus.Unknown
            : gates.Any(gate => gate.Status == AgentDisplayStatus.Fail) ? AgentDisplayStatus.Fail
            : gates.Count(gate => gate.Status == AgentDisplayStatus.Pass) > 0
                && gates.All(gate => gate.Status is AgentDisplayStatus.Pass or AgentDisplayStatus.Inherited)
                    ? AgentDisplayStatus.Pass : AgentDisplayStatus.Unknown;

        return new(proposal.PreviewId.Value ?? "", proposal.BaseRevisionId.ToString(),
            proposal.CandidateRevisionId.ToString(), MapChanges(source.Changes.Adds, source.CardNames),
            MapChanges(source.Changes.Removes, source.CardNames),
            source.Status == AgentStoredProposalStatus.Pending && canAccept, proposal.BaseRevisionId != current, gateStatus, proposal.Rationale ?? "")
        {
            BlobHash = source.BlobHash,
            Status = source.Status,
            DecidedAt = decision?.RecordedAt,
            DecisionReason = decision?.Rationale,
            DecisionOutcome = outcome,
            GoalsMetBefore = before.Count(met => met == true),
            GoalsMetAfter = measuredGoals.Count(AgentEvaluationPolicy.IsReportedMet),
            GoalsMeasured = measuredGoals.Length,
            GoalsNotKnownBefore = before.Count(met => met is null),
            BaseRevisionLabel = label(proposal.BaseRevisionId),
            CandidateRevisionLabel = label(proposal.CandidateRevisionId),
            Goals = goals.Select(MapGoal).ToArray(),
            Gates = gates,
            MeasuredEvidence = goals.Where(goal => goal.Measurement is not null).Select(goal => goal.Reason).ToArray(),
            QualitativeJudgment = proposal.QualitativeJudgment.Select(judgment => judgment.Reason).ToArray(),
            Unknowns = evaluationGates.Where(gate => gate.Status == AgentEvaluationGateStatus.Unknown).Select(gate => gate.Reason)
                .Concat(goals.Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown).Select(goal => goal.Reason)).ToArray(),
            TradeOffs = tradeOffs.Select(goal => goal.Reason).ToArray(),
            EvidenceSources = goals.SelectMany(goal => goal.EvidenceIds ?? [])
                .Concat(proposal.QualitativeJudgment.SelectMany(judgment => judgment.EvidenceIds))
                .Distinct().Select(id => id.ToString()).ToArray()
        };
    }

    internal static IReadOnlyList<AgentCardChange> MapChanges(IReadOnlyList<AgentCardQuantity> rows,
        IReadOnlyDictionary<Guid, string> cardNames) =>
        rows.Select(card => new AgentCardChange(cardNames.GetValueOrDefault(card.CardId)
            ?? card.CardId.ToString(), card.Quantity, card.Zone)).ToArray();
}
