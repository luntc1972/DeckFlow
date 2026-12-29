using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Records failures observed after calling the agent CLI.</summary>
internal sealed class AgentCliFailureRecorder(
    IAgentHostEnvironment host,
    AgentCliFailureLog failureLog,
    AgentCliFailureJournal journal)
{
    /// <summary>Creates the failure, records it in the journal, and logs a warning.</summary>
    internal AgentCliFailure Record(
        AgentCliInvocation invocation,
        AgentCliRunResult run,
        AgentCliEnvelopeParseResult parse,
        AgentCliMappedOutcome mapped,
        Func<string?>? getSentence = null)
    {
        var runRoot = AgentRunRootRules.Normalize(host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable));
        var failure = AgentCliFailures.Create(invocation, run, parse, mapped, runRoot);
        if (getSentence?.Invoke() is { } sentence)
        {
            failure = failure with { Sentence = sentence };
        }

        journal.Record(failure);
        failureLog.Log(invocation, run, failure, runRoot);
        return failure;
    }
}
