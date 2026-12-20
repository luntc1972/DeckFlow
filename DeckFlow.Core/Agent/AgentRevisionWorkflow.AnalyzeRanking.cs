namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    private IReadOnlyList<AgentAnalyzeRankingGroup> RankAnalyzeVersions(
        AgentRunState state, IReadOnlyList<AgentRevisionEligibility> passing, List<AgentAnalyzeFinding> unknowns)
    {
        var pairs = new Dictionary<(Guid, Guid), int?>();
        var evidence = new Dictionary<Guid, HashSet<Guid>>();
        var modelOrdered = new HashSet<Guid>();
        foreach (var version in passing)
        {
            evidence.Add(version.Revision.Revision.RevisionId, version.Evaluation.Goals
                .Where(goal => goal.Status != AgentGoalEvaluationStatus.Unknown).SelectMany(goal => goal.EvidenceIds).ToHashSet());
        }

        for (var i = 0; i < passing.Count; i++)
        {
            var baseline = passing[i].Revision;
            for (var j = i + 1; j < passing.Count; j++)
            {
                var candidate = passing[j].Revision;
                var before = baseline.Revision.RevisionId;
                var after = candidate.Revision.RevisionId;
                var goals = CompareAnalyzeGoals(state, baseline, candidate);
                var (order, usesModelJudgment) = CompareAnalyzePriority(goals);
                pairs.Add((before, after), order);
                pairs.Add((after, before), -order);
                if (usesModelJudgment)
                {
                    modelOrdered.Add(before);
                    modelOrdered.Add(after);
                }

                var ids = goals.SelectMany(goal => goal.EvidenceIds).Distinct().ToArray();
                evidence[before].UnionWith(ids);
                evidence[after].UnionWith(ids);
                if (order is null)
                {
                    var unresolved = goals.Where(goal => AnalyzeGoalChange(goal) is null).ToArray();
                    if (unresolved.Length == 0)
                    {
                        unknowns.Add(new AgentAnalyzeFinding
                        {
                            VersionId = after,
                            ComparedToVersionId = before,
                            EvidenceIds = ids,
                            Reason = goals.Length == 0 ? "No measured or assessed goals are sealed for comparison."
                                : "Conflicting changes at the same sealed priority prevent ordering these versions."
                        });
                    }
                    unknowns.AddRange(unresolved.Select(goal => GoalFinding(after, goal, before)));
                }
            }
        }

        var remaining = evidence.Keys.ToList();
        var ranking = new List<AgentAnalyzeRankingGroup>();
        while (remaining.Count > 0)
        {
            var group = remaining.Where(id => !remaining.Any(other => id != other && pairs[(id, other)] > 0)).ToList();
            if (group.Count == 0)
            {
                group.AddRange(remaining);
            }

            // A lower group is supported only when every member of the higher group beats it.
            while (true)
            {
                var unresolved = remaining.FirstOrDefault(id => !group.Contains(id)
                    && !group.All(higher => pairs[(higher, id)] < 0));
                if (unresolved == Guid.Empty)
                {
                    break;
                }
                group.Add(unresolved);
            }

            var relation = group.Count == 1 ? AgentAnalyzeRankingRelation.Ordered
                : group.All(id => group.All(other => id == other || pairs[(id, other)] == 0))
                    ? AgentAnalyzeRankingRelation.Tied : AgentAnalyzeRankingRelation.Incomparable;
            ranking.Add(new AgentAnalyzeRankingGroup
            {
                Relation = relation,
                Basis = group.Any(modelOrdered.Contains)
                    ? AgentAnalyzeRankingBasis.ModelJudgment : AgentAnalyzeRankingBasis.Measured,
                VersionIds = group.ToArray(),
                EvidenceIds = group.SelectMany(id => evidence[id]).Distinct().Order().ToArray()
            });
            remaining.RemoveAll(group.Contains);
        }

        return ranking.ToArray();
    }

    private AgentGoalEvaluation[] CompareAnalyzeGoals(
        AgentRunState state, AgentEvaluationRevision baseline, AgentEvaluationRevision candidate)
    {
        var request = EvaluationRequest(state, baseline, candidate, final: true);
        return state.RunSpec.Goals.Select((goal, index) => (goal, index))
            .Select(pair => AgentEvaluationGoals.Assess(request, pair.goal, pair.index, [], reportAllEvidenceProblems: true))
            // Why: Built-in goals can block ordering when unknown; their known values remain eligibility evidence.
            .Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown
                || goal.Goal.Kind is AgentGoalKind.StrategicAssessment or AgentGoalKind.Castability or AgentGoalKind.RoleCount or AgentGoalKind.Bracket)
            .OrderBy(goal => goal.Goal.Priority).ToArray();
    }

    private static (int? Order, bool UsesModelJudgment) CompareAnalyzePriority(IReadOnlyList<AgentGoalEvaluation> goals)
    {
        if (goals.Count == 0 || goals.Any(goal => AnalyzeGoalChange(goal) is null))
        {
            return (null, false);
        }

        foreach (var priority in goals.GroupBy(goal => goal.Goal.Priority))
        {
            var changes = priority.Select(goal => (goal.Goal.Kind, Direction: AnalyzeGoalChange(goal)))
                .Where(change => change.Direction != 0).ToArray();
            var directions = changes.Select(change => change.Direction).Distinct().ToArray();
            if (directions.Length == 1)
            {
                return (directions[0], changes.Any(change => change.Kind == AgentGoalKind.StrategicAssessment));
            }

            if (directions.Length > 1)
            {
                return (null, false);
            }
        }
        return (0, false);
    }

    private static int? AnalyzeGoalChange(AgentGoalEvaluation goal)
    {
        if (goal.Status == AgentGoalEvaluationStatus.Unknown)
        {
            return null;
        }

        if (goal.BaselineAssessment is { } before && goal.CandidateAssessment is { } after)
        {
            return after.CompareTo(before);
        }

        return goal.Delta is not { } delta ? null : goal.Goal.Direction switch
        {
            AgentGoalDirection.Increase => Math.Sign(delta),
            AgentGoalDirection.Decrease => -Math.Sign(delta),
            _ => delta == 0 ? 0 : null
        };
    }
}
