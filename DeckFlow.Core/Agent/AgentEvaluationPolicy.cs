using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Agent;

/// <summary>Evaluates a proposed revision against the goals and constraints in the run seal.</summary>
public static class AgentEvaluationPolicy
{
    private const int TradeOffLimit = 8;

    /// <summary>Compares revision evidence and explains the disposition under the sealed policy.</summary>
    public static AgentEvaluationResult Evaluate(AgentEvaluationRequest request) => Evaluate(request, gateBaseline: null);

    internal static AgentEvaluationResult Evaluate(AgentEvaluationRequest request, AgentEvaluationRevision? gateBaseline)
    {
        var current = request.Candidate ?? request.Baseline;
        var isBuild = request.Spec.Mode == AgentMode.Build;
        var buildDraft = isBuild && !request.IsFinal && current.Validation.TotalCardCount < DeckLegality.CommanderDeckSize;
        // Why: Build drafts have incomparable measurements. Final goals use only the completed deck.
        var goalRequest = isBuild ? request with { Baseline = current, Candidate = null } : request;
        IReadOnlyList<string> packageBlockers = buildDraft ? [] : AgentEvaluationGates.PackageBlockers(request, current);
        var completedPackages = CompletedPackages(request, packageBlockers);
        AgentGoalEvaluation[] goals = buildDraft ? [] : request.Spec.Goals
            .Select((goal, index) => AgentEvaluationGoals.Assess(goalRequest, goal, index, packageBlockers, completedPackages: completedPackages))
            .OrderBy(result => result.Goal.Priority).ToArray();
        var gateRequest = gateBaseline is null ? request : request with { Baseline = gateBaseline };
        var gates = AgentEvaluationGates.Check(gateRequest, current, packageBlockers);
        gates.AddRange(goals.Where(goal => goal.Goal.IsHard).Select(AgentEvaluationGoals.CheckHardGoal));
        var failedGate = gates.FirstOrDefault(gate => gate.Status == AgentEvaluationGateStatus.Failed);
        var unknownGate = gates.FirstOrDefault(gate => gate.Status == AgentEvaluationGateStatus.Unknown);

        var isTrim = request.Spec.Mode == AgentMode.Trim;
        if (isTrim && (failedGate is not null || unknownGate is not null))
        {
            goals = goals.Select(goal => goal.Goal.Kind == AgentGoalKind.DeckCount && IsBenefit(goal)
                ? goal with
                {
                    Status = AgentGoalEvaluationStatus.Neutral,
                    Reason = "Count reduction cannot count as trim progress while a hard requirement is violated or unknown."
                }
                : goal).ToArray();
        }

        var countGoals = goals.Where(goal => goal.Goal.Kind == AgentGoalKind.DeckCount).ToArray();
        var trimProgress = isTrim && request.Candidate is not null && failedGate is null && unknownGate is null
            && current.Validation.TotalCardCount >= DeckLegality.CommanderDeckSize
            && current.Validation.TotalCardCount < request.Baseline.Validation.TotalCardCount
            && (countGoals.Length == 0 || countGoals.Any(IsBenefit));
        AgentGoalEvaluation[] tradeOffs = request.Candidate is null || isBuild ? [] : goals.Where(IsTradeOff).Take(TradeOffLimit).ToArray();

        AgentEvaluationResult Result(AgentEvaluationDecision decision, string reason, AgentEvaluationStoppingReason? stop) =>
            new()
            {
                Decision = decision,
                Reason = reason,
                StoppingReason = stop,
                Goals = goals,
                Gates = gates.ToArray(),
                TradeOffs = tradeOffs,
                TrimCountProgress = trimProgress
            };

        if (failedGate is not null)
        {
            var failureStop = failedGate.ErrorCode switch
            {
                AgentErrorCode.BlockedInfeasible => AgentEvaluationStoppingReason.BlockedInfeasible,
                AgentErrorCode.DeadlineExpired or AgentErrorCode.BudgetExhausted => AgentEvaluationStoppingReason.Exhausted,
                _ => AgentEvaluationStoppingReason.Blocked
            };
            return Result(AgentEvaluationDecision.Rejected, failedGate.Reason, failureStop);
        }

        if (unknownGate is not null)
        {
            return Result(AgentEvaluationDecision.ExplorationOnly, unknownGate.Reason, AgentEvaluationStoppingReason.Blocked);
        }

        // Why: Build previews and finish judge the completed deck against the same strategic requirements.
        var unmetBuildStrategy = isBuild && !buildDraft
            ? goals.FirstOrDefault(goal => goal.Goal.Kind == AgentGoalKind.StrategicAssessment
                && goal.Status == AgentGoalEvaluationStatus.Assessed
                && goal.BaselineAssessment != AgentQualitativeAssessment.Favorable)
            : null;
        var unmetBuildStrategyReason = unmetBuildStrategy is null ? null
            : $"Strategic goal {unmetBuildStrategy.GoalIndex} requires a Favorable assessment. {unmetBuildStrategy.Reason}";
        var measuredGoals = goals.Where(goal => goal.Goal.Kind != AgentGoalKind.StrategicAssessment).ToArray();
        var satisfied = (isBuild || goals.Length == 0 || measuredGoals.Length > 0)
            && current.Validation.TotalCardCount == DeckLegality.CommanderDeckSize
            && gates.All(gate => gate.Status == AgentEvaluationGateStatus.Passed)
            && measuredGoals.All(goal => IsSatisfied(goal, goalRequest.Candidate is not null))
            && (!isBuild || goals.All(goal => goal.Status != AgentGoalEvaluationStatus.Unknown))
            && unmetBuildStrategy is null;
        var searchStop = request.SearchExhausted ? AgentEvaluationStoppingReason.Exhausted
            : AgentEvaluationStoppingReason.NoImprovementAmongEvaluated;

        if (request.Candidate is null)
        {
            // Why: A completed Build deck cannot finish while a goal has unknown evidence.
            if (isBuild && !buildDraft && goals.FirstOrDefault(goal => goal.Status == AgentGoalEvaluationStatus.Unknown) is { } unknown)
            {
                return Result(AgentEvaluationDecision.NoEdit, unknown.Reason, AgentEvaluationStoppingReason.Blocked);
            }

            return satisfied
                ? Result(AgentEvaluationDecision.NoEdit, "The baseline already satisfies the sealed goals without an edit.",
                    AgentEvaluationStoppingReason.AlreadySatisfied)
                : Result(AgentEvaluationDecision.NoEdit,
                    unmetBuildStrategyReason ?? "No edit was proposed and the baseline objective remains unmet or unknown.",
                    searchStop);
        }

        if (isBuild)
        {
            // Why: Restoring a valid ancestor does not have to advance construction.
            if (buildDraft && request.IsModelRollback)
            {
                return Result(AgentEvaluationDecision.ExplorationOnly, "The ancestor is a valid construction draft.", null);
            }

            if (buildDraft && current.Validation.TotalCardCount > request.Baseline.Validation.TotalCardCount)
            {
                return Result(AgentEvaluationDecision.Accepted, "The draft advances toward 100 cards.",
                    request.SearchExhausted ? AgentEvaluationStoppingReason.Exhausted : null);
            }

            if (satisfied)
            {
                return Result(AgentEvaluationDecision.Accepted, "The completed deck meets the sealed requirements.",
                    AgentEvaluationStoppingReason.Satisfied);
            }

            var unknown = goals.FirstOrDefault(goal => goal.Status == AgentGoalEvaluationStatus.Unknown);
            return unknown is not null
                ? Result(AgentEvaluationDecision.ExplorationOnly, unknown.Reason, AgentEvaluationStoppingReason.Blocked)
                : Result(AgentEvaluationDecision.Rejected,
                    buildDraft ? "The draft must add to the deck count."
                        : unmetBuildStrategyReason ?? "The completed deck does not meet the sealed goals.",
                    AgentEvaluationStoppingReason.Blocked);
        }

        var regression = goals.FirstOrDefault(goal => goal.Status == AgentGoalEvaluationStatus.RegressionBeyondTolerance);
        if (regression is not null)
        {
            return Result(AgentEvaluationDecision.Rejected, regression.Reason, AgentEvaluationStoppingReason.Blocked);
        }

        var unknownGoal = goals.FirstOrDefault(goal => goal.Status == AgentGoalEvaluationStatus.Unknown);
        if (unknownGoal is not null)
        {
            return Result(AgentEvaluationDecision.ExplorationOnly, $"Goal evidence is incomplete. {unknownGoal.Reason}", searchStop);
        }

        var benefit = goals.FirstOrDefault(goal => IsBenefit(goal)
            || (goal.Goal.Kind == AgentGoalKind.RequiredPackage && goal.Goal.Subject is { } subject
                && completedPackages.Contains(subject)));
        var packageProgress = completedPackages.Where(package => !goals.Any(goal =>
            goal.Goal.Kind == AgentGoalKind.RequiredPackage && goal.Goal.Subject == package)).ToArray();
        if (benefit is null && !trimProgress && !request.ConformProgress && packageProgress.Length == 0)
        {
            return Result(AgentEvaluationDecision.ExplorationOnly,
                "No measured improvement or supported qualitative benefit was found.", searchStop);
        }

        var downside = goals.FirstOrDefault(IsDownside);
        var blockingDownside = goals.FirstOrDefault(goal => IsDownside(goal)
            && (benefit is null || goal.Goal.Priority < benefit.Goal.Priority
                || (goal.Goal.Priority == benefit.Goal.Priority && QualitativeChange(goal) < 0)));
        if (blockingDownside is not null)
        {
            return Result(AgentEvaluationDecision.ExplorationOnly,
                $"The sealed priorities do not put a benefit ahead of the regression. {blockingDownside.Reason}", searchStop);
        }

        const string conformReason = "The proposal strictly reduces inherited violating quantities while preserving the hard requirements.";
        var progressReason = request.ConformProgress ? conformReason
            : "The trim proposal reduces the count toward the target while preserving the hard requirements.";
        if (packageProgress.Length > 0)
        {
            var packageReason = string.Join(" ", packageProgress.Select(AgentEvaluationGoals.PackageCompletionReason));
            progressReason = request.ConformProgress ? $"{packageReason} {conformReason}" : packageReason;
        }

        var reason = benefit?.Reason ?? progressReason;
        if (downside is not null)
        {
            reason += downside.Goal.Priority == benefit?.Goal.Priority
                ? $" The sealed tolerance permits the documented regression at the same priority. {downside.Reason}"
                : $" The higher-priority benefit takes precedence over the documented regression. {downside.Reason}";
        }

        AgentEvaluationStoppingReason? stop = satisfied ? AgentEvaluationStoppingReason.Satisfied
            : request.SearchExhausted ? AgentEvaluationStoppingReason.Exhausted : null;
        return Result(AgentEvaluationDecision.Accepted, reason, stop);
    }

    private static HashSet<string> CompletedPackages(AgentEvaluationRequest request, IReadOnlyList<string> packageBlockers)
    {
        // Why: Model rollbacks can proceed without progress and must keep their original assessment.
        if (request.Spec.Mode != AgentMode.Tune || request.Candidate is null || request.IsModelRollback)
        {
            return [];
        }

        // The package gate already checks the candidate's exact quantities and any required witness.
        return request.Spec.Constraints.RequiredPackages
            .Where(package => !packageBlockers.Contains(package.Id, StringComparer.Ordinal)
                && AgentComboInventory.HasRequiredCardShortage(request.Baseline.Revision.Entries, package))
            .Select(package => package.Id).ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsBenefit(AgentGoalEvaluation goal) =>
        goal.Status == AgentGoalEvaluationStatus.Improved || QualitativeChange(goal) > 0;

    private static bool IsDownside(AgentGoalEvaluation goal) =>
        goal.Status == AgentGoalEvaluationStatus.ToleratedRegression || QualitativeChange(goal) < 0;

    private static int QualitativeChange(AgentGoalEvaluation goal) =>
        goal.BaselineAssessment is { } before && goal.CandidateAssessment is { } after
            ? after.CompareTo(before)
            : 0;

    private static bool IsTradeOff(AgentGoalEvaluation goal) =>
        IsDownside(goal) || goal.Status == AgentGoalEvaluationStatus.RegressionBeyondTolerance
        || (goal.EvidenceIds.Count > 0 && (goal.Status is AgentGoalEvaluationStatus.Neutral or AgentGoalEvaluationStatus.Assessed));

    /// <summary>
    /// Reports whether a goal is met. Non-strategic goals use the run satisfaction rule.
    /// Strategic goals must pass the same status and bounds checks and have a favorable candidate assessment.
    /// Outside Build, strategic assessments inform trade-offs and reporting without gating satisfaction.
    /// Build requires a Favorable assessment for every strategic goal on a complete deck.
    /// </summary>
    public static bool IsReportedMet(AgentGoalEvaluation goal) =>
        // Why: Baseline-only evaluations compare the baseline to itself and cannot be Improved.
        MeetsGoal(goal, hasCandidate: true, includeStrategicAssessment: true);

    internal static bool IsSatisfied(AgentGoalEvaluation goal, bool hasCandidate) =>
        MeetsGoal(goal, hasCandidate, includeStrategicAssessment: false);

    /// <summary>Reports whether the stored before value met the goal, or returns null when no before value was recorded.</summary>
    public static bool? WasReportedMetBefore(AgentGoalEvaluation goal)
    {
        if (goal.Measurement?.Before is not { } before)
        {
            return null;
        }

        var definition = goal.Goal;
        if (before < definition.Floor || before > definition.Ceiling)
        {
            return false;
        }

        return definition.Floor.HasValue || definition.Ceiling.HasValue || definition.Direction == AgentGoalDirection.Maintain;
    }

    private static bool MeetsGoal(AgentGoalEvaluation goal, bool hasCandidate, bool includeStrategicAssessment)
    {
        if (goal.Status is AgentGoalEvaluationStatus.Unknown or AgentGoalEvaluationStatus.RegressionBeyondTolerance
            || goal.MeetsBounds == false)
        {
            return false;
        }

        return goal.Goal.Kind switch
        {
            AgentGoalKind.DeckCount or AgentGoalKind.RequiredPackage => true,
            AgentGoalKind.StrategicAssessment => includeStrategicAssessment && goal.CandidateAssessment == AgentQualitativeAssessment.Favorable,
            _ => goal.Goal.Direction == AgentGoalDirection.Maintain || goal.Goal.Floor.HasValue || goal.Goal.Ceiling.HasValue
                || (hasCandidate && goal.Status == AgentGoalEvaluationStatus.Improved)
        };
    }
}
