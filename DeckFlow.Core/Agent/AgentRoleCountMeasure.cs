namespace DeckFlow.Core.Agent;

/// <summary>Counts final role assignments and packages complete counts as goal evidence.</summary>
public static class AgentRoleCountMeasure
{
    /// <summary>The version of the RoleCount evidence producer.</summary>
    public const string ProducerVersion = "2";

    /// <summary>Counts entries in all zones when category data and card assignments are complete.</summary>
    public static AgentRoleCountResult Measure(
        AgentDeckRevision revision,
        IReadOnlyDictionary<Guid, AgentRoleCountCardAssignment> assignments,
        bool categoryDataAvailable,
        bool assignmentSucceeded,
        string? subject)
    {
        if (subject is null)
        {
            return new AgentRoleCountResult("RoleCount subject is missing.");
        }

        if (!categoryDataAvailable)
        {
            return new AgentRoleCountResult("Category data was unavailable.");
        }

        if (!assignmentSucceeded)
        {
            return new AgentRoleCountResult("Role assignment failed.");
        }

        decimal count = 0;
        foreach (var entry in revision.Entries)
        {
            if (!assignments.TryGetValue(entry.CardId, out var assignment))
            {
                return new AgentRoleCountResult($"Deck card {entry.CardId} is missing from the role assignment.");
            }

            if (!assignment.Resolved)
            {
                return new AgentRoleCountResult($"Deck card {entry.CardId} could not be resolved for role assignment.");
            }

            // Why: Role keys are case-sensitive even if the supplied set uses another comparer.
            if (assignment.Roles.Contains(subject, StringComparer.Ordinal))
            {
                count += entry.Quantity;
            }
        }

        return new AgentRoleCountResult(count);
    }

    /// <summary>Wraps the count with its sealed settings and knowledge snapshot, or forwards its omission reason.</summary>
    public static AgentGoalMeasurement CreateMeasurement(
        AgentRunSpec spec,
        AgentDeckRevision revision,
        int goalIndex,
        AgentRoleCountResult result,
        string localContentHash,
        DateTimeOffset observedAt,
        string categoryLookupMode,
        bool oracleTagRolesEnabled = false,
        bool oracleTagRolesApplied = false,
        string? oracleTagRoleIndexHash = null)
    {
        if (result.Value is not decimal value)
        {
            return new AgentGoalMeasurement { OmissionReason = result.OmissionReason };
        }

        // Why: Role assignment inputs must participate in comparison without changing sealed settings.
        var fixedOptions = new Dictionary<string, string>
        {
            ["categoryLookupMode"] = categoryLookupMode,
            ["oracleTagRolesEnabled"] = oracleTagRolesEnabled.ToString(),
            ["oracleTagRolesApplied"] = oracleTagRolesApplied.ToString(),
            ["oracleTagRoleIndexHash"] = oracleTagRoleIndexHash ?? string.Empty,
        };
        // Why: The goal index is the store key and retrieves the sealed subject when supplied.
        if (spec.Goals[goalIndex].Subject is { } subject)
        {
            fixedOptions["subject"] = subject;
        }

        return new AgentGoalMeasurement
        {
            Evidence = AgentGoalEvidenceEnvelope.Create(
                spec, revision, AgentGoalKind.RoleCount, new AgentGoalObservation { Value = value },
                ProducerVersion, observedAt, fixedOptions, localContentHash)
        };
    }
}
