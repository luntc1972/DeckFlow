namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    /// <summary>Compares indexed analyze revisions using only stored evidence and the run seal.</summary>
    public AgentRunStoreResult<AgentAnalyzeResult> CompareAnalyzeVersions(string runId)
    {
        var opened = _store.Open(runId);
        if (opened.Value is not { } state)
        {
            return Fail<AgentAnalyzeResult>(opened.Error!.Value, opened.Diagnostic);
        }
        if (state.RunSpec.Mode != AgentMode.Analyze)
        {
            return Fail<AgentAnalyzeResult>(AgentErrorCode.AnalyzeOperationUnavailable);
        }

        var initialId = state.InitialRevisionId ?? state.CurrentRevisionId;
        var lineage = new List<AgentAnalyzeLineage> { new() { VersionId = initialId } };
        lineage.AddRange(state.AnalyzeVersions.Values.OrderBy(version => version.Depth).ThenBy(version => version.VersionId)
            .Select(version => new AgentAnalyzeLineage
            {
                VersionId = version.VersionId,
                ParentVersionId = version.ParentVersionId,
                Source = version.Source
            }));
        var revisions = new Dictionary<Guid, AgentDeckRevision>();
        foreach (var version in lineage)
        {
            var read = _store.ReadRevision(runId, version.VersionId);
            if (read.Value is not { } revision)
            {
                return Fail<AgentAnalyzeResult>(read.Error!.Value, read.Diagnostic);
            }
            revisions.Add(version.VersionId, revision);
        }

        var readEvidence = _store.ReadAnalyzeEvidence(runId, state, revisions);
        if (readEvidence.Value is not { } evidence)
        {
            return Fail<AgentAnalyzeResult>(readEvidence.Error!.Value, readEvidence.Diagnostic);
        }

        var assessed = revisions.ToDictionary(pair => pair.Key,
            pair => AssessEligibility(state, pair.Value, evidence.ForRevision(pair.Key)));
        var initial = assessed[initialId];
        var passing = assessed.Values.Where(result => result.Status == AgentRevisionEligibilityStatus.Eligible).ToArray();
        var failing = assessed.Where(pair => pair.Value.Status != AgentRevisionEligibilityStatus.Eligible).ToArray();
        var diagnosis = initial.Evaluation.Goals.Where(goal => !AgentEvaluationPolicy.IsSatisfied(goal, hasCandidate: false))
            .Select(goal => GoalFinding(initialId, goal)).ToList();
        diagnosis.AddRange(initial.Violations.Concat(initial.Unknowns)
            .Select(gate => GateFinding(initialId, initial, gate)));
        var unknowns = assessed.SelectMany(pair => pair.Value.Evaluation.Goals
            .Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown)
            .Select(goal => GoalFinding(pair.Key, goal))
            .Concat(pair.Value.Unknowns.Select(gate => GateFinding(pair.Key, pair.Value, gate)))).ToList();
        var tradeOffs = new List<AgentAnalyzeFinding>();
        foreach (var (versionId, candidate) in assessed.Where(pair => pair.Key != initialId))
        {
            var goals = CompareAnalyzeGoals(state, initial.Revision, candidate.Revision);
            tradeOffs.AddRange(goals.Where(goal => AnalyzeGoalChange(goal) < 0
                    || goal.Status is AgentGoalEvaluationStatus.ToleratedRegression or AgentGoalEvaluationStatus.RegressionBeyondTolerance)
                .Select(goal => GoalFinding(versionId, goal, initialId)));
        }
        foreach (var (versionId, revision) in revisions)
        {
            foreach (var card in revision.Entries.Where(card => !CanonicalNames.ContainsKey(card.CardId)))
            {
                unknowns.Add(new AgentAnalyzeFinding
                {
                    VersionId = versionId,
                    Reason = $"Canonical name for card {card.CardId:D} is unavailable.",
                    EvidenceIds = []
                });
            }
        }
        diagnosis.AddRange(tradeOffs);

        var ranking = RankAnalyzeVersions(state, passing, unknowns);
        var notices = new List<AgentAnalyzeFinding>();
        foreach (var (versionId, version) in assessed)
        {
            // Why: Ranking groups carry evidence IDs, so report reuse even when it produces no unknown or trade-off.
            foreach (var (index, notice) in version.Revision.GoalEvidenceReuseNotices ?? new Dictionary<int, string>())
            {
                var goal = state.RunSpec.Goals[index];
                notices.Add(new AgentAnalyzeFinding
                {
                    VersionId = versionId,
                    Reason = $"Goal {index} ({goal.Subject ?? goal.Kind.ToString()}): Evaluated revision {notice}",
                    EvidenceIds = [version.Revision.GoalEvidence[index].EvidenceId]
                });
            }
        }

        var goldfishUnavailable = AgentGoldfishSettingsValidator.TryValidate(state.RunSpec.ToolSettings,
            state.RunSpec.Constraints.RequiredPackages, out _, out var rejection)
            ? null : $"Invalid sealed goldfish setting '{rejection.ParameterName}' ({rejection.Reason}).";
        return AgentRunStoreResult<AgentAnalyzeResult>.Success(new AgentAnalyzeResult
        {
            Diagnosis = diagnosis.ToArray(),
            Ranking = ranking,
            FailingVersions = failing.Select(pair => new AgentAnalyzeFailure
            {
                VersionId = pair.Key,
                Violations = pair.Value.Violations,
                Unknowns = pair.Value.Unknowns
            }).ToArray(),
            GoldfishContext = goldfishUnavailable is null ? assessed.Keys.Select(versionId =>
            {
                var observation = assessed[versionId].Status == AgentRevisionEligibilityStatus.Eligible
                    ? evidence.Goldfish.GetValueOrDefault(versionId) : null;
                return new AgentAnalyzeGoldfishContext
                {
                    VersionId = versionId,
                    EvidenceId = observation?.EvidenceId,
                    Status = observation?.Status,
                    Summary = observation?.Result
                };
            }).ToArray() : [],
            GoldfishUnavailable = goldfishUnavailable,
            TradeOffs = tradeOffs.ToArray(),
            Unknowns = unknowns.ToArray(),
            Notices = notices.ToArray(),
            Lineage = lineage.ToArray(),
            ExactList = revisions.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<AgentAnalyzeCard>)pair.Value.Entries
                .Select(card => new AgentAnalyzeCard
                {
                    Name = CanonicalNames.GetValueOrDefault(card.CardId),
                    Quantity = card.Quantity,
                    Zone = card.Zone
                }).OrderBy(card => card.Zone).ThenBy(card => card.Name, StringComparer.Ordinal).ToArray())
        });
    }

    /// <summary>Checks whether an analyze version can be goldfished before an observation is reserved.</summary>
    public AgentRunStoreResult<AgentEvaluationResult> CheckAnalyzeGoldfishEligibility(
        string runId, AgentRunState state, AgentDeckRevision revision)
    {
        var evidence = _store.ReadAnalyzeEvidence(runId, state,
            new Dictionary<Guid, AgentDeckRevision> { [revision.RevisionId] = revision });
        if (evidence.Value is not { } stored)
        {
            return Fail<AgentEvaluationResult>(evidence.Error!.Value, evidence.Diagnostic);
        }

        var result = AssessEligibility(state, revision, stored.ForRevision(revision.RevisionId));
        var blocked = result.Violations.Concat(result.Unknowns).FirstOrDefault();
        return blocked is null ? AgentRunStoreResult<AgentEvaluationResult>.Success(result.Evaluation)
            : Fail<AgentEvaluationResult>(blocked.ErrorCode ?? (result.Status == AgentRevisionEligibilityStatus.Failed
                ? AgentErrorCode.RevisionRejected : AgentErrorCode.RevisionEvidenceMissing), blocked.Reason);
    }

    private static AgentAnalyzeFinding GoalFinding(Guid versionId, AgentGoalEvaluation goal, Guid? baseline = null) => new()
    {
        VersionId = versionId,
        ComparedToVersionId = baseline,
        Reason = $"Goal {goal.GoalIndex} ({goal.Goal.Subject ?? goal.Goal.Kind.ToString()}): {goal.Reason}"
            + (baseline is null && goal.Measurement?.Before is { } value
                ? FormattableString.Invariant($" Stored measurement: {value} {goal.Goal.Unit}.") : ""),
        EvidenceIds = goal.EvidenceIds
    };

    private static AgentAnalyzeFinding GateFinding(Guid versionId, AgentRevisionEligibility result, AgentEvaluationGate gate) => new()
    {
        VersionId = versionId,
        Reason = gate.Reason,
        EvidenceIds = gate.GoalIndex is { } index
            ? result.Evaluation.Goals.First(goal => goal.GoalIndex == index).EvidenceIds
            : gate.ValidationReason == AgentDeckValidationReason.RequiredPackage && result.Revision.PackageEvidence is { } evidence
                ? [evidence.ReusedEvidenceId ?? evidence.EvidenceId] : []
    };
}
