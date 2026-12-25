using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Maps validated CLI replies and process exit codes to Workbench outcomes.</summary>
internal static class AgentCliOutcomeMapper
{
    /// <summary>Classifies the result of a CLI invocation.</summary>
    internal static AgentCliMappedOutcome Map(AgentCliEnvelopeParseResult parse, int? exitCode)
    {
        if (parse.Problem != AgentCliEnvelopeProblem.None || parse.Envelope is not { } envelope)
        {
            return new(AgentWorkbenchOutcome.ExecutionFailure, null);
        }

        if (exitCode == 0 && envelope.Ok)
        {
            return new(AgentWorkbenchOutcome.Succeeded, null);
        }

        if (envelope.Family == AgentCliEnvelopeFamily.Tool)
        {
            return envelope.ErrorCode switch
            {
                "input" => new(AgentWorkbenchOutcome.MalformedInput, null),
                "knowledge-unavailable" => new(AgentWorkbenchOutcome.Rejected, null),
                "unresolved-cards" => new(AgentWorkbenchOutcome.Rejected, AgentErrorCode.UnresolvedCards),
                "invalid-deck" => new(AgentWorkbenchOutcome.Rejected, AgentErrorCode.InvalidDeck),
                _ => new(AgentWorkbenchOutcome.ExecutionFailure, null)
            };
        }

        var code = ReadAgentErrorCode(envelope.ErrorCode);
        return (exitCode, code) switch
        {
            (2, _) => new(AgentWorkbenchOutcome.MalformedInput, null),
            (4, AgentErrorCode.StaleRevision) => new(AgentWorkbenchOutcome.Stale, code),
            (4, AgentErrorCode.ObservationCancelled) => new(AgentWorkbenchOutcome.Cancelled, code),
            (4, AgentErrorCode.ObservationTimedOut) => new(AgentWorkbenchOutcome.TimedOut, code),
            (4, _) => new(AgentWorkbenchOutcome.Rejected, code),
            (5, AgentErrorCode.BudgetExhausted or AgentErrorCode.DeadlineExpired) =>
                new(AgentWorkbenchOutcome.Exhausted, code),
            _ => new(AgentWorkbenchOutcome.ExecutionFailure, null)
        };
    }

    private static AgentErrorCode? ReadAgentErrorCode(string? name)
    {
        // TryParse also accepts numbers and combines comma-separated names. IsDefined
        // would accept a combination such as 1 | 2 because 3 is a declared value.
        return Enum.TryParse<AgentErrorCode>(name, ignoreCase: false, out var code)
            && string.Equals(Enum.GetName(code), name, StringComparison.Ordinal)
            ? code
            : null;
    }
}
