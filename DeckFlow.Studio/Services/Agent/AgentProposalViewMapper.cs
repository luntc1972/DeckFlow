using System.Globalization;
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

    internal static AgentEvaluationRow MapGoal(AgentGoalEvaluation goal) => MapGoal(goal, useThresholds: true);

    internal static AgentEvaluationRow MapGoal(AgentGoalEvaluation goal, bool useThresholds)
    {
        var definition = goal.Goal;
        var before = goal.Measurement?.Before;
        var after = goal.Measurement?.After;
        var (beforeText, afterText) = useThresholds && definition.Unit != AgentGoalUnit.None
            ? FormatMeasuredGoalValues(definition, before, after)
            : (FormatGoalValue(before), FormatGoalValue(after));

        return new AgentEvaluationRow(AgentDisplayText.Format(definition.Kind), GoalStatus(goal), beforeText,
            afterText, definition.Unit)
        { Detail = goal.Reason, Target = FormatGoalTarget(definition) };
    }

    internal static IEnumerable<AgentEvaluationGate> EvaluationGates(IReadOnlyList<AgentEvaluationGate>? gates) =>
        (gates ?? []).OfType<AgentEvaluationGate>();

    internal static IEnumerable<AgentGoalEvaluation> EvaluationGoals(IReadOnlyList<AgentGoalEvaluation>? goals) =>
        (goals ?? []).OfType<AgentGoalEvaluation>().Where(goal => goal.Goal is not null);

    internal static string? FormatGoalValue(decimal? value) =>
        FormatExactGoalValue(RoundGoalValue(value));

    private static string? FormatExactGoalValue(decimal? value) =>
        value?.ToString("0.############################", CultureInfo.InvariantCulture);

    private static decimal? RoundGoalValue(decimal? value, Func<decimal, bool>? preservesThresholds = null)
    {
        if (value is not { } stored)
        {
            return null;
        }

        for (var places = 2; places < 28; places++)
        {
            var rounded = decimal.Round(stored, places, MidpointRounding.AwayFromZero);
            if (preservesThresholds is null || preservesThresholds(rounded))
            {
                return rounded;
            }
        }

        return stored;
    }

    private static (string? Before, string? After) FormatMeasuredGoalValues(AgentGoal goal, decimal? before, decimal? after)
    {
        var minimum = goal.MinimumImprovement ?? 0m;
        var tolerance = goal.RegressionTolerance ?? 0m;
        decimal[] offsets = goal.Direction switch
        {
            AgentGoalDirection.Increase => [0m, minimum, -tolerance],
            AgentGoalDirection.Decrease => [0m, -minimum, tolerance],
            _ => [0m, -tolerance, tolerance]
        };

        bool PreservesBounds(decimal value, decimal? stored) =>
            (goal.Floor is not { } floor || value.CompareTo(floor) == stored.GetValueOrDefault().CompareTo(floor))
            && (goal.Ceiling is not { } ceiling || value.CompareTo(ceiling) == stored.GetValueOrDefault().CompareTo(ceiling));

        var roundedBefore = RoundGoalValue(before, value => PreservesBounds(value, before));
        var roundedAfter = RoundGoalValue(after, value => PreservesBounds(value, after));
        if (before is { } storedBefore && after is { } storedAfter)
        {
            bool PreservesProgress(decimal value, decimal baseline) =>
                offsets.All(offset =>
                    CompareProgress(value, baseline, offset) == CompareProgress(storedAfter, storedBefore, offset));

            if (!PreservesProgress(roundedAfter.GetValueOrDefault(), roundedBefore.GetValueOrDefault()))
            {
                // Try the shortest pair first, then add precision without moving either progress comparison.
                roundedBefore = RoundGoalValue(storedBefore, value =>
                    PreservesBounds(value, before) && PreservesProgress(storedAfter, value));
                var shownBefore = roundedBefore.GetValueOrDefault();
                roundedAfter = RoundGoalValue(storedAfter, value => PreservesBounds(value, after)
                    && PreservesProgress(value, storedBefore) && PreservesProgress(value, shownBefore));
            }
        }

        return (FormatExactGoalValue(roundedBefore), FormatExactGoalValue(roundedAfter));
    }

    private static int CompareProgress(decimal value, decimal baseline, decimal offset)
    {
        try
        {
            return (value - baseline).CompareTo(offset);
        }
        catch (OverflowException)
        {
            // A delta outside the decimal range is beyond every representable offset in its direction.
            return value.CompareTo(baseline);
        }
    }

    private static string FormatGoalTarget(AgentGoal goal)
    {
        if (goal.Unit == AgentGoalUnit.None)
        {
            return "no fixed target";
        }

        var criteria = new List<string>();
        var floor = FormatExactGoalValue(goal.Floor);
        var ceiling = FormatExactGoalValue(goal.Ceiling);
        if (floor is not null && ceiling is not null)
        {
            criteria.Add($"{floor} to {ceiling}");
        }
        else if (floor is not null)
        {
            criteria.Add($"at least {floor}");
        }
        else if (ceiling is not null)
        {
            criteria.Add($"at most {ceiling}");
        }

        var minimum = FormatExactGoalValue(goal.MinimumImprovement);
        criteria.Add(goal.Direction switch
        {
            AgentGoalDirection.Increase => minimum is null ? "higher is better" : $"increase by at least {minimum}",
            AgentGoalDirection.Decrease => minimum is null ? "lower is better" : $"decrease by at least {minimum}",
            _ => "keep"
        });

        if (FormatExactGoalValue(goal.RegressionTolerance) is { } tolerance)
        {
            criteria.Add(goal.Direction switch
            {
                AgentGoalDirection.Increase => $"a drop of up to {tolerance} is tolerated",
                AgentGoalDirection.Decrease => $"a rise of up to {tolerance} is tolerated",
                _ => $"a change of up to {tolerance} is tolerated"
            });
        }

        return string.Join("; ", criteria);
    }

    internal static AgentWorkbenchProposal MapProposal(AgentProposalSource source, Guid current, Func<Guid, string> label)
    {
        var proposal = source.Preview;
        var evaluation = proposal.Evaluation;
        var goals = (evaluation.Goals ?? []).Select((goal, index) => (Goal: goal, Index: index))
            .Where(row => row.Goal?.Goal is not null).ToArray();
        var measuredGoals = goals.Where(row => row.Goal.Goal.Kind != AgentGoalKind.StrategicAssessment).ToArray();
        var strategicGoals = goals.Where(row => row.Goal.Goal.Kind == AgentGoalKind.StrategicAssessment).ToArray();
        var before = measuredGoals.Select(row => AgentEvaluationPolicy.WasReportedMetBefore(row.Goal)).ToArray();
        var outcome = AgentProposalRound.DecisionOutcome(source);
        var decision = outcome is null ? null : source.Decision;
        var strategicGoalIndices = strategicGoals.Select(row => row.Goal.GoalIndex).ToHashSet();
        var evaluationGates = (evaluation.Gates ?? []).Select((gate, index) => (Gate: gate, Index: index))
            .Where(row => row.Gate is not null).ToArray();
        var previewId = proposal.PreviewId.Value;
        string? RowId(string kind, int index) =>
            previewId is null ? null : FormattableString.Invariant($"p-{previewId}-{kind}-{index}");

        var gates = evaluationGates.Select(row =>
        {
            var gate = MapGate(row.Gate);
            // A stored hard-goal gate can include its goal's entire reason.
            return gate with
            {
                RowId = RowId("gate", row.Index),
                Label = row.Gate.GoalIndex is { } index && strategicGoalIndices.Contains(index)
                    ? AgentDisplayText.Format(AgentGoalKind.StrategicAssessment) : gate.Label
            };
        }).ToArray();
        var tradeOffs = EvaluationGoals(evaluation.TradeOffs).ToArray();
        var hasCompleteEvaluation = tradeOffs.Length == evaluation.TradeOffs?.Count
            && evaluationGates.Length == evaluation.Gates?.Count
            && goals.Length == evaluation.Goals?.Count && goals.All(row => row.Goal.EvidenceIds is not null);
        var baseLabel = label(proposal.BaseRevisionId);
        var acceptanceEvaluation = hasCompleteEvaluation ? evaluation : evaluation with
        {
            Gates = evaluationGates.Select(row => row.Gate).ToArray(),
            Goals = goals.Select(row => row.Goal).ToArray()
        };
        var (canAccept, acceptanceReason) = AgentProposalAcceptance.CanAccept(acceptanceEvaluation, proposal.BaseRevisionId == current);
        var policyReason = acceptanceReason switch
        {
            AgentProposalAcceptanceReason.StaleBase =>
                $"This proposal was made against {baseLabel}. The run is now at {label(current)}.",
            _ when !hasCompleteEvaluation => "The proposal evaluation is incomplete.",
            AgentProposalAcceptanceReason.DecisionNotAccepted => string.IsNullOrWhiteSpace(evaluation.Reason)
                ? "The proposal evaluation was not accepted." : evaluation.Reason,
            _ => null
        };
        var countParts = new List<(string Text, string? RowId)>();
        AddCount(evaluationGates.Where(row => row.Gate.Status == AgentEvaluationGateStatus.Failed)
            .Select(row => RowId("gate", row.Index)).ToArray(), "failed gate");
        AddCount(evaluationGates.Where(row => row.Gate.Status == AgentEvaluationGateStatus.Unknown)
            .Select(row => RowId("gate", row.Index)).ToArray(), "unknown gate");
        AddCount(goals.Where(row => row.Goal.Status == AgentGoalEvaluationStatus.Unknown)
            .Select(row => RowId("goal", row.Index)).ToArray(), "unknown goal");

        void AddCount(string?[] rowIds, string label)
        {
            if (rowIds.Length > 0)
            {
                var text = FormattableString.Invariant($"{rowIds.Length} {label}{(rowIds.Length == 1 ? "" : "s")}");
                countParts.Add((text, rowIds[0]));
            }
        }

        var gateStatus = !hasCompleteEvaluation ? AgentDisplayStatus.Unknown
            : gates.Any(gate => gate.Status == AgentDisplayStatus.Fail) ? AgentDisplayStatus.Fail
            : gates.Count(gate => gate.Status == AgentDisplayStatus.Pass) > 0
                && gates.All(gate => gate.Status is AgentDisplayStatus.Pass or AgentDisplayStatus.Inherited)
                    ? AgentDisplayStatus.Pass : AgentDisplayStatus.Unknown;

        return new(proposal.PreviewId.Value ?? "", proposal.BaseRevisionId.ToString(),
            proposal.CandidateRevisionId.ToString(), MapChanges(source.Changes.Adds, source.CardNames),
            MapChanges(source.Changes.Removes, source.CardNames),
            source.Status == AgentStoredProposalStatus.Pending && hasCompleteEvaluation && canAccept, proposal.BaseRevisionId != current, gateStatus, proposal.Rationale ?? "")
        {
            BlobHash = source.BlobHash,
            Status = source.Status,
            DecidedAt = decision?.RecordedAt,
            DecisionReason = decision?.Rationale,
            DecisionOutcome = outcome,
            GoalsMetBefore = before.Count(met => met == true),
            GoalsMetAfter = measuredGoals.Count(row => AgentEvaluationPolicy.IsReportedMet(row.Goal)),
            GoalsMeasured = measuredGoals.Length,
            GoalsNotKnownBefore = before.Count(met => met is null),
            BaseRevisionLabel = baseLabel,
            EvaluationCountsBlock = countParts.Count == 0 ? null
                : new(AgentAcceptBlock.CountsPrefix + string.Join(", ", countParts.Select(part => part.Text)) + ".",
                    previewId is null ? [] : countParts),
            AcceptancePolicyBlock = policyReason is null ? null : new(policyReason, []),
            CandidateRevisionLabel = label(proposal.CandidateRevisionId),
            Goals = measuredGoals.Select(row => MapGoal(row.Goal) with
            {
                RowId = RowId("goal", row.Index)
            }).ToArray(),
            Gates = gates,
            MeasuredEvidence = measuredGoals.Where(row => row.Goal.Measurement is not null).Select(row => row.Goal.Reason).ToArray(),
            QualitativeJudgment = proposal.QualitativeJudgment.Select(judgment => judgment.Reason).ToArray(),
            Unknowns = evaluationGates.Where(row => row.Gate.Status == AgentEvaluationGateStatus.Unknown
                    && (row.Gate.GoalIndex is not { } index || !strategicGoalIndices.Contains(index))).Select(row => row.Gate.Reason)
                .Concat(measuredGoals.Where(row => row.Goal.Status == AgentGoalEvaluationStatus.Unknown).Select(row => row.Goal.Reason)).ToArray(),
            UnknownStrategicGoals = strategicGoals.Where(row => row.Goal.Status == AgentGoalEvaluationStatus.Unknown)
                .Select(row => new AgentEvaluationRow(AgentDisplayText.Format(row.Goal.Goal.Kind), AgentDisplayStatus.Unknown, null, null, default)
                {
                    RowId = RowId("goal", row.Index)
                }).ToArray(),
            TradeOffs = tradeOffs.Select(goal => goal.Reason).ToArray(),
            EvidenceSources = measuredGoals.SelectMany(row => row.Goal.EvidenceIds ?? [])
                .Distinct().Select(id => id.ToString()).ToArray(),
            JudgmentEvidenceSources = proposal.QualitativeJudgment.SelectMany(judgment => judgment.EvidenceIds)
                .Distinct().Select(id => id.ToString()).ToArray()
        };
    }

    internal static IReadOnlyList<AgentCardChange> MapChanges(IReadOnlyList<AgentCardQuantity> rows,
        IReadOnlyDictionary<Guid, string> cardNames) =>
        rows.Select(card => new AgentCardChange(cardNames.GetValueOrDefault(card.CardId)
            ?? card.CardId.ToString(), card.Quantity, card.Zone)).ToArray();
}
