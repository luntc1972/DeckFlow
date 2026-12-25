namespace DeckFlow.Core.Agent;

/// <summary>Measures and explains outcomes for the goals in the sealed policy.</summary>
internal static class AgentEvaluationGoals
{
    internal static AgentGoalEvaluation Assess(
        AgentEvaluationRequest request, AgentGoal goal, int index, IReadOnlyList<string> packageBlockers,
        bool reportAllEvidenceProblems = false, IReadOnlySet<string>? completedPackages = null)
    {
        var result = AssessGoal(request, goal, index, packageBlockers, reportAllEvidenceProblems, completedPackages);
        var reason = result.Reason;
        var evaluated = request.Candidate ?? request.Baseline;
        if (evaluated.GoalEvidenceReuseNotices?.GetValueOrDefault(index) is { } evaluatedNotice)
        {
            reason = AppendReuseNotice(reason, $"Evaluated revision {evaluatedNotice}");
        }

        // Why: A comparison may use earlier evidence on either revision. A single-deck assessment reports it once.
        if (evaluated.Revision.RevisionId != request.Baseline.Revision.RevisionId
            && request.Baseline.GoalEvidenceReuseNotices?.GetValueOrDefault(index) is { } baselineNotice)
        {
            reason = AppendReuseNotice(reason, $"Baseline revision {baselineNotice}");
        }

        return reason == result.Reason ? result : result with { Reason = reason };
    }

    internal static string PackageCompletionReason(string packageId) =>
        $"Required package '{packageId}' had incomplete cards in the baseline and is verified on the candidate.";

    internal static string AppendReuseNotice(string? reason, string notice)
    {
        // Why: A reuse notice can be the whole reason and needs no separator on its own.
        return string.IsNullOrEmpty(reason) ? notice : $"{reason} {notice}";
    }

    private static AgentGoalEvaluation AssessGoal(
        AgentEvaluationRequest request, AgentGoal goal, int index, IReadOnlyList<string> packageBlockers,
        bool reportAllEvidenceProblems, IReadOnlySet<string>? completedPackages)
    {
        var result = new AgentGoalEvaluation
        {
            GoalIndex = index,
            Goal = goal,
            Status = AgentGoalEvaluationStatus.Unknown,
            Reason = "The goal has no supported evaluation evidence."
        };

        var current = request.Candidate ?? request.Baseline;
        if (goal.Kind == AgentGoalKind.DeckCount)
        {
            return Measure(result, request.Baseline.Validation.TotalCardCount, current.Validation.TotalCardCount, request.Candidate is not null);
        }

        if (goal.Kind == AgentGoalKind.RequiredPackage)
        {
            var package = request.Spec.Constraints.RequiredPackages.FirstOrDefault(package => package.Id == goal.Subject);
            if (package is null || packageBlockers.Contains(package.Id, StringComparer.Ordinal))
            {
                return result with { Reason = "The required package could not be verified on the evaluated revision." };
            }

            return result with
            {
                Status = AgentGoalEvaluationStatus.Assessed,
                Reason = completedPackages?.Contains(package.Id) == true
                    ? PackageCompletionReason(package.Id)
                    : $"Required package '{package.Id}' is verified on the evaluated revision.",
                EvidenceIds = package.RequiresSpellbookEvidence && current.PackageEvidence is { } evidence
                    ? [evidence.ReusedEvidenceId ?? evidence.EvidenceId] : []
            };
        }

        if (!AgentGoalKinds.IsBuiltInAssessed(goal.Kind))
        {
            return result;
        }

        var before = request.Baseline.GoalEvidence.GetValueOrDefault(index);
        var after = current.GoalEvidence.GetValueOrDefault(index);
        result = result with { EvidenceIds = EvidenceIds(before, after) };

        var problems = EvidenceProblems();
        var problem = reportAllEvidenceProblems ? string.Join(" ", problems) : problems.FirstOrDefault();
        if (!string.IsNullOrEmpty(problem))
        {
            return result with { Reason = problem };
        }

        var baselineObservation = before!.Result!;
        var candidateObservation = after!.Result!;
        if (goal.Kind == AgentGoalKind.StrategicAssessment)
        {
            return AssessStrategy(result, baselineObservation, candidateObservation);
        }

        if (baselineObservation.Value is not { } baselineValue || candidateObservation.Value is not { } candidateValue
            || !HasValidUnitValue(goal.Unit, baselineValue) || !HasValidUnitValue(goal.Unit, candidateValue))
        {
            return result with { Reason = "The observation lacks a valid measurement in the sealed unit." };
        }

        result = Measure(result, baselineValue, candidateValue, request.Candidate is not null);
        return result with { Reason = result.Reason + Explain(candidateObservation.Reason) };

        IEnumerable<string> EvidenceProblems()
        {
            foreach (var reason in RevisionProblems(current, after))
            {
                yield return $"Evaluated revision evidence could not be used. {reason}";
            }

            if (request.Candidate is null)
            {
                yield break;
            }

            foreach (var reason in RevisionProblems(request.Baseline, before))
            {
                yield return $"Baseline revision evidence could not be used. {reason}";
            }

            if (before is not null && after is not null)
            {
                foreach (var reason in AgentEvaluationEvidence.CompareProblems(before, after))
                {
                    yield return reason;
                }
            }
        }

        IEnumerable<string> RevisionProblems(AgentEvaluationRevision revision, AgentEvidence<AgentGoalObservation>? evidence) =>
            evidence is null && revision.GoalEvidenceOmissions?.GetValueOrDefault(index) is { } omission
                ? [omission]
                : AgentEvaluationEvidence.CheckProblems(request, revision.Revision, evidence);
    }

    internal static AgentEvaluationGate CheckHardGoal(AgentGoalEvaluation goal)
    {
        var (status, reason) = goal.Status == AgentGoalEvaluationStatus.Unknown
            ? (AgentEvaluationGateStatus.Unknown, $"Required goal evidence is unknown. {goal.Reason}")
            : goal.MeetsBounds == false
                ? (AgentEvaluationGateStatus.Failed, $"Hard goal floor or ceiling is violated. {goal.Reason}")
                : (AgentEvaluationGateStatus.Passed, $"Required goal evidence is available and any sealed bounds are met. {goal.Reason}");
        return new AgentEvaluationGate { Status = status, GoalIndex = goal.GoalIndex, Reason = reason };
    }

    private static AgentGoalEvaluation AssessStrategy(
        AgentGoalEvaluation result, AgentGoalObservation before, AgentGoalObservation after)
    {
        if (before.Assessment is not { } baseline || after.Assessment is not { } candidate
            || !Enum.IsDefined(baseline) || !Enum.IsDefined(candidate)
            || string.IsNullOrWhiteSpace(before.Reason) || string.IsNullOrWhiteSpace(after.Reason))
        {
            return result with { Reason = "Qualitative assessment lacks a supported judgment and reason for each revision." };
        }

        return result with
        {
            Status = AgentGoalEvaluationStatus.Assessed,
            BaselineAssessment = baseline,
            CandidateAssessment = candidate,
            Reason = (baseline == candidate
                ? $"Qualitative assessment remains {candidate}."
                : $"Qualitative assessment changed from {baseline} to {candidate}.")
                + Explain(after.Reason)
        };
    }

    private static AgentGoalEvaluation Measure(AgentGoalEvaluation result, decimal before, decimal after, bool hasCandidate)
    {
        var goal = result.Goal;
        var delta = after - before;
        var signedProgress = goal.Direction switch
        {
            AgentGoalDirection.Increase => delta,
            AgentGoalDirection.Decrease => -delta,
            _ => -Math.Abs(delta)
        };
        var meetsBounds = (!goal.Floor.HasValue || after >= goal.Floor) && (!goal.Ceiling.HasValue || after <= goal.Ceiling);
        var (status, reason) = Classify(signedProgress, goal);
        if (!meetsBounds)
        {
            var violatesFloor = after < goal.Floor;
            var bound = violatesFloor ? goal.Floor : goal.Ceiling;
            var (observed, limit) = AgentGoalReasonNumber.FormatPair(after, bound.GetValueOrDefault());
            var violation = violatesFloor
                ? $"Observed {observed} violates the sealed floor {limit}."
                : $"Observed {observed} violates the sealed ceiling {limit}.";
            reason = $"{violation} {reason}";
        }

        return result with
        {
            Status = status,
            Reason = reason,
            Measurement = new AgentMeasuredCriterion
            {
                Goal = goal,
                Before = before,
                After = hasCandidate ? after : null,
                Status = AgentEvidenceStatus.Available,
                EvidenceIds = result.EvidenceIds
            },
            Delta = hasCandidate ? delta : null,
            MeetsBounds = meetsBounds
        };
    }

    /// <summary>Classifies measured progress using the goal's sealed tolerance, which defaults to zero.</summary>
    private static (AgentGoalEvaluationStatus Status, string Reason) Classify(decimal progress, AgentGoal goal)
    {
        if (progress < 0)
        {
            // Why: The user decided on 2026-12-12 that an unsealed tolerance permits no measured regression.
            var tolerance = goal.RegressionTolerance ?? 0;
            var regression = -progress;
            var (measured, limit) = AgentGoalReasonNumber.FormatPair(regression, tolerance);
            return regression <= tolerance
                ? (AgentGoalEvaluationStatus.ToleratedRegression,
                    $"Regression {measured} is within sealed tolerance {limit}.")
                : (AgentGoalEvaluationStatus.RegressionBeyondTolerance,
                    $"Regression {measured} exceeds sealed tolerance {limit}.");
        }

        var minimum = goal.MinimumImprovement ?? 0;
        if (progress > 0)
        {
            var (measured, limit) = AgentGoalReasonNumber.FormatPair(progress, minimum);
            return progress >= minimum
                ? (AgentGoalEvaluationStatus.Improved,
                    $"Progress {measured} meets sealed minimum improvement {limit}.")
                : (AgentGoalEvaluationStatus.Neutral,
                    $"Progress {measured} falls below sealed minimum improvement {limit}.");
        }

        return (AgentGoalEvaluationStatus.Neutral, "The measurement is unchanged and provides no measured improvement.");
    }

    private static bool HasValidUnitValue(AgentGoalUnit unit, decimal value) => unit switch
    {
        AgentGoalUnit.Count => value >= 0 && value == decimal.Truncate(value),
        AgentGoalUnit.PercentagePoints => value is >= 0 and <= 100,
        _ => false
    };

    private static Guid[] EvidenceIds(params AgentEvidence<AgentGoalObservation>?[] observations) =>
        observations.Where(evidence => evidence is not null)
            .Select(evidence => evidence!.ReusedEvidenceId ?? evidence.EvidenceId)
            .Distinct().ToArray();

    private static string Explain(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? string.Empty
            : " " + (reason.Length <= 240 ? reason : reason[..240] + "…");
}
