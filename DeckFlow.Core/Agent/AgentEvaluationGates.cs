using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Agent;

/// <summary>Projects common validation and verified package evidence into evaluation gates.</summary>
internal static class AgentEvaluationGates
{
    internal static List<AgentEvaluationGate> Check(
        AgentEvaluationRequest request,
        AgentEvaluationRevision revision,
        IReadOnlyList<string> packageBlockers)
    {
        var validation = revision.Validation;
        var gates = new List<AgentEvaluationGate>();
        var feasibility = request.Baseline.Validation.Feasibility is { Conflicts.Count: > 0 } baseline
            ? baseline : validation.Feasibility;
        if (feasibility is { Conflicts.Count: > 0 })
        {
            gates.Add(new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Failed,
                ErrorCode = AgentErrorCode.BlockedInfeasible,
                Reason = feasibility.DescribeConflicts()
            });
        }

        foreach (var issue in validation.Failures)
        {
            if (issue.Reason != AgentDeckValidationReason.GameChangerCap)
            {
                gates.Add(Failure(request, revision, issue));
            }
        }

        foreach (var issue in validation.Unknowns)
        {
            if (issue.Reason != AgentDeckValidationReason.GameChangerCapUnknown)
            {
                gates.Add(FromIssue(AgentEvaluationGateStatus.Unknown, issue));
            }
        }

        if (request.IsFinal && validation.TotalCardCount != DeckLegality.CommanderDeckSize
            && !validation.Failures.Any(issue => issue.Reason == AgentDeckValidationReason.CardCount))
        {
            gates.Add(new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Failed,
                ValidationReason = AgentDeckValidationReason.CardCount,
                Reason = "Final revision does not meet the required deck count."
            });
        }

        foreach (var package in packageBlockers)
        {
            gates.Add(new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Unknown,
                ValidationReason = AgentDeckValidationReason.RequiredPackage,
                Reason = $"Required package '{package}' lacks verification."
            });
        }

        if (gates.Count == 0)
        {
            gates.Add(new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Passed,
                Reason = "Common deck validation and required package checks passed."
            });
        }

        if (request.Spec.Constraints.GameChangerCap is { } cap)
        {
            gates.Add(CheckCap(request, revision, cap));
        }

        if (request.Candidate is not null)
        {
            gates.Add(CheckBudget(request));
        }

        return gates;
    }

    internal static IReadOnlyList<string> PackageBlockers(AgentEvaluationRequest request, AgentEvaluationRevision revision)
    {
        var evidence = revision.PackageEvidence;
        var inventory = evidence is not null && IsUsablePackageEvidence(request, revision.Revision, evidence)
            ? evidence.Result
            : null;
        return AgentComboInventory.GetRequiredPackageBlockers(request.Spec, revision.Revision.Entries, inventory);
    }

    internal static bool IsUsablePackageEvidence(
        AgentEvaluationRequest request, AgentDeckRevision revision, AgentEvidence<AgentComboInventory> evidence) =>
        evidence.Provider == AgentProvider.Spellbook
        && AgentEvaluationEvidence.Check(request, revision, evidence, allowPartial: true) is null;

    private static AgentEvaluationGate CheckBudget(AgentEvaluationRequest request)
    {
        var seal = request.Spec.Authorization.Budget;
        var charged = request.ChargedCost;
        var limits = seal.Limits;
        if (charged is not { Observations: >= 0, Proposals: >= 0, AcceptedRevisions: >= 0 }
            || limits is not { Observations: >= 0, Proposals: >= 0, AcceptedRevisions: >= 0 }
            || seal.StartedAt == default || seal.Deadline <= seal.StartedAt || request.EvaluatedAt < seal.StartedAt)
        {
            return new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Unknown,
                Reason = "Charged operations or the sealed budget window could not be verified."
            };
        }

        if (request.EvaluatedAt >= seal.Deadline)
        {
            return new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Failed,
                ErrorCode = AgentErrorCode.DeadlineExpired,
                Reason = "The sealed deadline has expired."
            };
        }

        var cost = AgentCostTable.For(request.IsModelRollback ? AgentOperation.Rollback : AgentOperation.Apply);
        if (charged.Observations > limits.Observations - cost.Observations
            || charged.Proposals > limits.Proposals - cost.Proposals
            || charged.AcceptedRevisions > limits.AcceptedRevisions - cost.AcceptedRevisions)
        {
            return new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Failed,
                ErrorCode = AgentErrorCode.BudgetExhausted,
                Reason = "The sealed budget has no capacity to accept the proposed revision."
            };
        }

        return new AgentEvaluationGate
        {
            Status = AgentEvaluationGateStatus.Passed,
            Reason = "The sealed deadline and budget allow candidate acceptance."
        };
    }

    private static AgentEvaluationGate CheckCap(AgentEvaluationRequest request, AgentEvaluationRevision revision, int cap)
    {
        var result = revision.Validation.GameChangerCap;
        if (result is null || result.Cap != cap || result.Status is not (AgentGameChangerCapStatus.Pass or AgentGameChangerCapStatus.Fail))
        {
            return new AgentEvaluationGate
            {
                Status = AgentEvaluationGateStatus.Unknown,
                ValidationReason = AgentDeckValidationReason.GameChangerCapUnknown,
                Reason = result is { Status: AgentGameChangerCapStatus.Unknown, Cap: var checkedCap } && checkedCap == cap
                    ? result.Diagnostic ?? "Game Changer cap status is unknown."
                    : "Game Changer cap status for the sealed cap is missing.",
                ErrorCode = AgentErrorCode.GameChangerCapUnknown
            };
        }

        if (result.Status == AgentGameChangerCapStatus.Fail)
        {
            var issue = revision.Validation.Failures.FirstOrDefault(issue => issue.Reason == AgentDeckValidationReason.GameChangerCap)
                ?? new AgentDeckValidationIssue
                {
                    Reason = AgentDeckValidationReason.GameChangerCap,
                    Detail = result.Diagnostic ?? "The sealed Game Changer cap is exceeded."
                };
            return Failure(request, revision, issue);
        }

        return new AgentEvaluationGate
        {
            Status = AgentEvaluationGateStatus.Passed,
            ValidationReason = AgentDeckValidationReason.GameChangerCap,
            Reason = "The revision meets the sealed Game Changer cap."
        };
    }

    private static AgentEvaluationGate Failure(
        AgentEvaluationRequest request, AgentEvaluationRevision revision, AgentDeckValidationIssue issue)
    {
        // The revision workflow supplies the conform classification. Other gates never use it.
        var inherited = request.Candidate is not null && !request.IsFinal
            && revision.Revision.BaseRevisionId == request.Baseline.Revision.RevisionId
            && revision.InheritedViolations.Contains(issue)
            && (issue.Reason switch
            {
                AgentDeckValidationReason.ProhibitedCard or AgentDeckValidationReason.CopyLimit =>
                    request.Baseline.Validation.Failures.Any(parent => parent.Reason == issue.Reason
                        && (issue.CardId is { } cardId ? parent.CardId == cardId : parent == issue)),
                AgentDeckValidationReason.GameChangerCap =>
                    request.Baseline.Validation.GameChangerCap is { Status: AgentGameChangerCapStatus.Fail },
                _ => false
            });
        return inherited
            ? FromIssue(AgentEvaluationGateStatus.Diagnostic, issue) with
            {
                Reason = $"Inherited violation on a non-final conform revision ({issue.Reason}). {issue.Detail}"
            }
            : FromIssue(AgentEvaluationGateStatus.Failed, issue);
    }

    private static AgentEvaluationGate FromIssue(AgentEvaluationGateStatus status, AgentDeckValidationIssue issue) =>
        new() { Status = status, ValidationReason = issue.Reason, Reason = $"Deck validation reported {issue.Reason}. {issue.Detail}" };
}
