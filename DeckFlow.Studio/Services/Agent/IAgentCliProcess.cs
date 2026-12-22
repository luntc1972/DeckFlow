namespace DeckFlow.Studio.Services.Agent;

/// <summary>
/// A started CLI process with redirected streams. Disposing closes all three streams.
/// Only the runner's execution disposes the process.
/// </summary>
internal interface IAgentCliProcess : IDisposable
{
    /// <summary>Gets the redirected standard input stream.</summary>
    Stream StandardInput { get; }

    /// <summary>Gets the redirected standard output stream.</summary>
    Stream StandardOutput { get; }

    /// <summary>Gets the redirected standard error stream.</summary>
    Stream StandardError { get; }

    /// <summary>Waits for the process to exit, with cancellation of the wait.</summary>
    Task WaitForExitAsync(CancellationToken cancellationToken);

    /// <summary>Gets the exit code of the exited process.</summary>
    int ExitCode { get; }

    /// <summary>Terminates the process and its descendants.</summary>
    void KillTree();
}
