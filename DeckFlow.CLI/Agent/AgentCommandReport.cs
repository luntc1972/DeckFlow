using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Exporting;

namespace DeckFlow.CLI.Agent;

internal static class AgentCommandReport
{
    internal static object QualitativeJudgments(AgentEvaluationResult evaluation) =>
        evaluation.Goals.Where(goal => goal.Goal.Kind == AgentGoalKind.StrategicAssessment)
            .Select(goal => new
            {
                Source = "model judgment",
                goal.GoalIndex,
                goal.Status,
                goal.CandidateAssessment,
                goal.Reason,
                goal.EvidenceIds
            }).ToArray();

    internal static object Status(AgentRunStore store, AgentRunState state, DateTimeOffset now)
    {
        var evaluation = state.Finalization is { } final
            ? ReadDecision<AgentEvaluationResult>(store, state, AgentOperation.Finish, final.SelectedRevisionId)
            : ReadDecision<AgentRevisionPreview>(store, state, AgentOperation.Apply, state.CurrentRevisionId)?.Evaluation;
        return new
        {
            State = state.Finalization is not null ? "Finalized" : BudgetError(state, now, BudgetGate.Status)?.ToString() ?? "Active",
            state.CurrentRevisionId,
            SelectedRevisionId = state.Finalization?.SelectedRevisionId,
            Budget = Cost(state, now, includeExhaustedCounters: true),
            state.RunSpec.Authorization.Budget.Deadline,
            EnabledFlags = state.RunSpec.ToolSettings.FeatureFlags.Where(flag => flag.Value).Select(flag => flag.Key).Order().ToArray(),
            Evidence = new
            {
                CachedObservations = state.ObservationCache.Count,
                ObservationHealth = state.ObservationHealth.Select(health => new
                {
                    health.Tool,
                    health.Source,
                    health.Status,
                    health.ObservedAt
                }).ToArray()
            },
            UnmetRequirements = UnmetGoals(state, evaluation),
            UnverifiedGates = evaluation?.Gates.Where(gate => gate.Status != AgentEvaluationGateStatus.Passed).ToArray()
        };
    }

    internal static object IncompleteBuild(AgentRunStore store, string runId,
        AgentRunStoreResult<AgentRunFinalization> finished, AgentEvaluationResult? evaluation)
    {
        var outcome = AgentCommandException.Require(store.BuildOutcome(runId));
        // Why: The applied preview can predate the evidence and judgments finish just used.
        if (evaluation is not null)
        {
            outcome = outcome with { StoppingReason = evaluation.StoppingReason };
        }

        if ((finished.Error is AgentErrorCode.GameChangerCapUnknown or AgentErrorCode.RevisionEvidenceMissing)
            && finished.Diagnostic is { } unknown && !outcome.Uncertainties.Contains(unknown, StringComparer.Ordinal))
        {
            outcome = outcome with { Uncertainties = [.. outcome.Uncertainties, unknown] };
        }

        var totalCardCount = outcome.Decklist.Sum(entry => (long)entry.Quantity);
        return new
        {
            Outcome = outcome,
            TotalCardCount = totalCardCount,
            MissingCardCount = 100 - totalCardCount
        };
    }

    internal static object Finish(AgentRunStore store, AgentRunState state,
        AgentRunFinalization finalization, AgentCommandCardCatalog catalog, DateTimeOffset now)
    {
        var runId = state.RunId.ToString("D");
        var selected = AgentCommandException.Require(store.ReadRevision(runId, finalization.SelectedRevisionId));
        var initial = AgentCommandException.Require(store.ReadRevision(runId, state.InitialRevisionId ?? state.CurrentRevisionId));
        var evaluation = ReadDecision<AgentEvaluationResult>(store, state, AgentOperation.Finish, selected.RevisionId);
        if (evaluation is null || selected.Entries.Any(card => !catalog.Names.ContainsKey(card.CardId)))
        {
            throw new AgentCommandException("The selected revision is missing its stored evaluation or canonical names.",
                AgentErrorCode.RevisionEvidenceMissing);
        }

        var preview = ReadDecision<AgentRevisionPreview>(store, state, AgentOperation.Apply, selected.RevisionId);
        var initialEvidence = preview?.Baseline.Revision.RevisionId == initial.RevisionId ? preview.Baseline : null;
        var outcome = AgentCommandException.Require(store.BuildOutcome(runId));
        var (adds, removes) = Diff(initial, selected);
        var entries = selected.Entries.Select(card => AgentCommandCardCatalog.ToEntry(card, catalog.Names[card.CardId])).ToList();
        var unmetGoals = UnmetGoals(state, evaluation);
        return new
        {
            finalization.SelectedRevisionId,
            finalization.DeckHash,
            InitialRevisionId = initial.RevisionId,
            RuleValid = evaluation.Gates.All(gate => gate.Status == AgentEvaluationGateStatus.Passed),
            // Why: The core policy stops once measured goals are satisfied. The report withholds
            // StrategicallyComplete while any goal, including a strategic goal, remains unmet.
            StrategicallyComplete = unmetGoals.Length == 0 && evaluation.StoppingReason is
                AgentEvaluationStoppingReason.AlreadySatisfied or AgentEvaluationStoppingReason.Satisfied,
            evaluation.StoppingReason,
            Outcome = outcome,
            Adds = adds,
            Removes = removes,
            CardIntent = state.GetIntentModel().GetCardIntents(selected.RevisionId),
            RequiredPackages = new
            {
                Before = Packages(state, initial, initialEvidence?.PackageEvidence),
                After = Packages(state, selected, preview?.Candidate.PackageEvidence)
            },
            FactualEvidence = new
            {
                evaluation.Gates,
                Measurements = evaluation.Goals.Where(goal => goal.Measurement is not null)
                    .Select(goal => new { goal.GoalIndex, goal.Measurement, goal.EvidenceIds, goal.Reason }).ToArray()
            },
            QualitativeJudgment = QualitativeJudgments(evaluation),
            Budget = Cost(state, now),
            UnmetRequirements = unmetGoals,
            Uncertainties = evaluation.Gates.Where(gate => gate.Status != AgentEvaluationGateStatus.Passed)
                .Select(gate => gate.Reason).Concat(evaluation.Goals.Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown)
                    .Select(goal => goal.Reason)).ToArray(),
            Untrusted = new { Decklist = MoxfieldTextExporter.ToText(entries, includeCommanderSection: true) }
        };
    }

    internal enum BudgetGate
    {
        AnyCounter,
        Preview,
        Import,
        Apply,
        Status
    }

    internal static AgentErrorCode? BudgetError(AgentRunState state, DateTimeOffset now, BudgetGate gate)
    {
        var seal = state.RunSpec.Authorization.Budget;
        if (now >= seal.Deadline)
        {
            return AgentErrorCode.DeadlineExpired;
        }

        var used = state.GetChargedCost();
        var proposalsSpent = used.Proposals >= seal.Limits.Proposals;
        var revisionsSpent = used.AcceptedRevisions >= seal.Limits.AcceptedRevisions;
        var exhausted = gate switch
        {
            // Why: The store checks Proposal capacity only after a preview cache miss.
            BudgetGate.Preview => false,
            BudgetGate.Import => proposalsSpent,
            BudgetGate.Apply => revisionsSpent,
            BudgetGate.Status => proposalsSpent && revisionsSpent,
            _ => proposalsSpent || revisionsSpent || used.Observations >= seal.Limits.Observations
        };
        return exhausted ? AgentErrorCode.BudgetExhausted : null;
    }

    private static object Cost(AgentRunState state, DateTimeOffset now, bool includeExhaustedCounters = false)
    {
        var seal = state.RunSpec.Authorization.Budget;
        var elapsed = (state.Finalization?.FinalizedAt ?? now) - seal.StartedAt;
        elapsed = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        var used = state.GetChargedCost();
        var usage = new
        {
            used.Observations,
            used.Proposals,
            used.AcceptedRevisions,
            Duration = elapsed
        };
        var remaining = new
        {
            Observations = Math.Max(0, seal.Limits.Observations - used.Observations),
            Proposals = Math.Max(0, seal.Limits.Proposals - used.Proposals),
            AcceptedRevisions = Math.Max(0, seal.Limits.AcceptedRevisions - used.AcceptedRevisions),
            Duration = seal.Limits.Duration > elapsed ? seal.Limits.Duration - elapsed : TimeSpan.Zero
        };
        if (!includeExhaustedCounters)
        {
            return new { seal.Limits, Used = usage, Remaining = remaining };
        }

        var exhaustedCounters = new List<string>();
        if (remaining.Observations == 0)
        {
            exhaustedCounters.Add(nameof(used.Observations));
        }

        if (remaining.Proposals == 0)
        {
            exhaustedCounters.Add(nameof(used.Proposals));
        }

        if (remaining.AcceptedRevisions == 0)
        {
            exhaustedCounters.Add(nameof(used.AcceptedRevisions));
        }

        return new
        {
            seal.Limits,
            Used = usage,
            Remaining = remaining,
            ExhaustedCounters = (IReadOnlyList<string>)exhaustedCounters
        };
    }

    private static object[] UnmetGoals(AgentRunState state, AgentEvaluationResult? evaluation)
    {
        if (evaluation is null)
        {
            return state.RunSpec.Goals.Select((goal, index) => (object)new
            {
                GoalIndex = index,
                goal.Kind,
                Status = AgentGoalEvaluationStatus.Unknown,
                Reason = "No stored evaluation verifies this goal."
            }).ToArray();
        }

        return evaluation.Goals.Where(goal => !AgentEvaluationPolicy.IsReportedMet(goal)).Select(goal => (object)new
        {
            goal.GoalIndex,
            goal.Goal.Kind,
            goal.Status,
            goal.Reason,
            goal.MeetsBounds
        }).ToArray();
    }

    private static object[] Packages(AgentRunState state, AgentDeckRevision revision, AgentEvidence<AgentComboInventory>? evidence) =>
        state.RunSpec.Constraints.RequiredPackages.Select(package => (object)new
        {
            package.Id,
            Cards = package.Cards.Select(card => new
            {
                card.CardId,
                card.Zone,
                Required = card.Quantity,
                Present = revision.Entries.Where(entry => entry.CardId == card.CardId && entry.Zone == card.Zone)
                    .Sum(entry => entry.Quantity)
            }).ToArray(),
            package.RequiresSpellbookEvidence,
            EvidenceId = evidence?.EvidenceId,
            EvidenceStatus = evidence?.Status,
            Blockers = evidence?.Result?.RequiredPackageBlockers
        }).ToArray();

    private static (IReadOnlyList<AgentCardQuantity> Adds, IReadOnlyList<AgentCardQuantity> Removes) Diff(
        AgentDeckRevision initial, AgentDeckRevision selected)
    {
        var before = Quantities(initial);
        var after = Quantities(selected);
        var adds = new List<AgentCardQuantity>();
        var removes = new List<AgentCardQuantity>();
        foreach (var key in before.Keys.Union(after.Keys).OrderBy(key => key.Zone).ThenBy(key => key.CardId))
        {
            var delta = after.GetValueOrDefault(key) - before.GetValueOrDefault(key);
            if (delta != 0)
            {
                var changes = delta > 0 ? adds : removes;
                changes.Add(new AgentCardQuantity
                {
                    CardId = key.CardId,
                    Quantity = Math.Abs(delta),
                    Zone = key.Zone
                });
            }
        }

        return (adds, removes);
    }

    private static Dictionary<(Guid CardId, AgentZone Zone), int> Quantities(AgentDeckRevision revision) =>
        revision.Entries.GroupBy(card => (card.CardId, card.Zone)).ToDictionary(group => group.Key, group => group.Sum(card => card.Quantity));

    private static T? ReadDecision<T>(AgentRunStore store, AgentRunState state, AgentOperation operation, Guid revisionId)
        where T : class
    {
        var hash = state.Decisions.LastOrDefault(decision => decision.Operation == operation && decision.RevisionId == revisionId)?
            .EvidenceHashes.FirstOrDefault();
        if (hash is null)
        {
            return null;
        }

        var blob = store.ReadBlob(state.RunId.ToString("D"), hash);
        return blob.Error is null ? blob.Value.Deserialize<T>(AgentCommandJson.Stored) : null;
    }
}
