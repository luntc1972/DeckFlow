namespace DeckFlow.Studio.Services.Agent;

/// <summary>The outcome and captured output of an agent CLI call.</summary>
/// <param name="OperationId">The caller's correlation ID.</param>
/// <param name="Completion">The outcome reported to the caller.</param>
/// <param name="ExitCode">The child exit code, when available.</param>
/// <param name="Stdout">The retained standard output bytes.</param>
/// <param name="StdoutTruncated">Whether the standard output exceeded its cap.</param>
/// <param name="StderrTail">The retained tail of standard error.</param>
/// <param name="Duration">The elapsed time at the reported outcome.</param>
/// <param name="CliPath">The selected CLI path.</param>
/// <param name="RunningOperationId">The operation ID of a conflicting mutation, if any.</param>
/// <param name="StartProblem">A Studio message explaining why the CLI could not start, if applicable.</param>
internal sealed record AgentCliRunResult(
    Guid OperationId,
    AgentCliCompletion Completion,
    int? ExitCode,
    byte[] Stdout,
    bool StdoutTruncated,
    string StderrTail,
    TimeSpan Duration,
    string CliPath,
    Guid? RunningOperationId,
    string? StartProblem);
