namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    private static readonly AgentDeckValidationReason[] ConformRestrictions =
    [
        AgentDeckValidationReason.ProhibitedCard,
        AgentDeckValidationReason.CopyLimit,
        AgentDeckValidationReason.GameChangerCap
    ];

    private static (AgentEvaluationRevision Candidate, bool Progress) CheckConform(
        AgentEvaluationRevision parent, AgentEvaluationRevision candidate)
    {
        var inherited = new List<AgentDeckValidationIssue>();
        long beforeTotal = 0;
        long afterTotal = 0;
        foreach (var reason in ConformRestrictions)
        {
            var parentIssues = parent.Validation.Failures.Where(issue => issue.Reason == reason).ToArray();
            if (parentIssues.Length == 0)
            {
                continue;
            }

            var before = Offenders(parent.Validation, reason);
            var after = Offenders(candidate.Validation, reason);
            if (before is null || after is null)
            {
                return Failure($"Canonical offending quantities for {reason} could not be verified.");
            }

            foreach (var (cardId, quantity) in after)
            {
                if (!before.TryGetValue(cardId, out var formerQuantity))
                {
                    return Failure($"{reason} would introduce a new offender, {cardId}.");
                }
                if (quantity > formerQuantity)
                {
                    return Failure($"{reason} would increase the violating quantity of retained offender {cardId}.");
                }
            }

            beforeTotal += before.Values.Sum();
            afterTotal += after.Values.Sum();
            inherited.AddRange(candidate.Validation.Failures.Where(issue => issue.Reason == reason));
        }

        if (beforeTotal > 0 && afterTotal >= beforeTotal)
        {
            return Failure("The proposal must strictly reduce the total inherited violating quantity.");
        }

        return (candidate with { InheritedViolations = inherited.ToArray() }, beforeTotal > 0);

        (AgentEvaluationRevision, bool) Failure(string detail) =>
            (AddFailure(candidate, new AgentDeckValidationIssue
            {
                Reason = AgentDeckValidationReason.Conform,
                Detail = detail
            }), false);
    }

    private static Dictionary<Guid, long>? Offenders(AgentDeckValidationResult validation, AgentDeckValidationReason reason)
    {
        if (reason == AgentDeckValidationReason.GameChangerCap)
        {
            return validation.GameChangerCap switch
            {
                { Status: AgentGameChangerCapStatus.Fail } cap => cap.Offenders.ToDictionary(item => item.CardId, item => item.Quantity),
                { Status: AgentGameChangerCapStatus.Pass } => new Dictionary<Guid, long>(),
                _ => null
            };
        }

        var issues = validation.Failures.Where(issue => issue.Reason == reason).ToArray();
        return issues.All(issue => issue is { CardId: not null, ViolatingQuantity: > 0 })
            ? issues.GroupBy(issue => issue.CardId!.Value)
                .ToDictionary(group => group.Key, group => group.Sum(issue => issue.ViolatingQuantity!.Value))
            : null;
    }
}
