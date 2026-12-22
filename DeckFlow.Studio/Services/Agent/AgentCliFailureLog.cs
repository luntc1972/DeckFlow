using Microsoft.Extensions.Logging;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Writes a scrubbed warning for a CLI failure.</summary>
/// <param name="logger">The Studio logger.</param>
internal sealed class AgentCliFailureLog(ILogger<AgentCliFailureLog> logger)
{
    /// <summary>Logs a failure observed by the caller.</summary>
    internal void Log(AgentCliInvocation invocation, AgentCliRunResult run, AgentCliFailure failure, string? runRoot) =>
        WriteWarning(logger, invocation, run.Completion, run.ExitCode, failure.CliErrorCode, run.StderrTail, runRoot);

    /// <summary>Writes the shared warning shape for observed and detached failures.</summary>
    internal static void WriteWarning(
        ILogger logger,
        AgentCliInvocation invocation,
        AgentCliCompletion completion,
        int? exitCode,
        string cliErrorCode,
        string stderrTail,
        string? runRoot)
    {
        var arguments = new List<string>();
        foreach (var argument in invocation.Arguments)
        {
            var flattened = argument.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            var scrubbed = AgentCliErrorText.Scrub(flattened, runRoot, out var missingSecretValue);
            arguments.Add(scrubbed);
            if (missingSecretValue || AgentCliErrorText.IsSecretName(scrubbed) ||
                (scrubbed != flattened && AgentCliErrorText.IsSecretName(flattened)))
            {
                if (arguments.Count < invocation.Arguments.Count)
                {
                    arguments.Add("<redacted>");
                }

                break;
            }
        }

        logger.LogWarning(
            "Agent CLI call {CorrelationId} {Command} failed: completion {Completion}, exit {ExitCode}, code {CliErrorCode}, arguments {Arguments}, stderr {StderrTail}",
            invocation.OperationId, AgentCliErrorText.Scrub(invocation.ExpectedCommand, runRoot), completion, exitCode,
            cliErrorCode, AgentCliErrorText.Cap(string.Join(" ", arguments)),
            AgentCliErrorText.Scrub(stderrTail, runRoot));
    }
}
