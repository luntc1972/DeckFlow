using System.ComponentModel;
using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Owns CLI execution and enforces per-call cancellation and admission rules.</summary>
internal sealed class AgentCliRunner(
    AgentCliLocator locator,
    IAgentHostEnvironment host,
    IAgentCliProcessStarter starter,
    AgentCliInFlightRegistry registry,
    AgentCliLimits limits,
    TimeProvider timeProvider,
    ILogger<AgentCliRunner> logger) : IAgentCliRunner
{
    /// <inheritdoc />
    public async Task<AgentCliRunResult> RunAsync(
        AgentCliInvocation invocation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var started = timeProvider.GetTimestamp();
        var cli = locator.Locate();
        var result = new AgentCliRunResult(
            invocation.OperationId, AgentCliCompletion.FailedToStart, null, [], false, "",
            TimeSpan.Zero, cli.Path, null, null);

        if (!cli.IsUsable)
        {
            return result with { StartProblem = cli.Problem ?? "The DeckFlow CLI could not be located." };
        }

        var runRoot = AgentRunRootRules.Normalize(host.GetEnvironmentVariable(IAgentHostEnvironment.RunRootVariable));
        if (runRoot is null)
        {
            return result with { StartProblem = "Set MTG_DATA_DIR to a valid absolute path." };
        }

        var startInfo = AgentCliStartInfoFactory.Create(
            cli, invocation, AgentCliEnvironment.Build(runRoot, host, invocation.ApiKeyFile));
        var mutating = invocation.Kind == AgentCliCallKind.Mutating;
        AgentCliInFlightReservation? reservation = null;
        if (mutating)
        {
            var call = new AgentCliInFlightCall(
                invocation.OperationId, invocation.RunId ?? Guid.Empty, invocation.ExpectedCommand, timeProvider.GetUtcNow());
            reservation = registry.TryBegin(call, out var runningOperationId);
            if (reservation is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return result with { Completion = AgentCliCompletion.AlreadyRunning, RunningOperationId = runningOperationId };
            }
        }

        using var deadline = mutating
            ? null
            : new CancellationTokenSource(invocation.Timeout ?? limits.ReadOnlyTimeout, timeProvider);
        IAgentCliProcess process;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            process = starter.Start(startInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            reservation?.Dispose();
            if (exception is Win32Exception win32)
            {
                logger.LogWarning("Agent CLI call {CorrelationId} {Command} start failed {ExceptionType} (native error {NativeErrorCode})",
                    invocation.OperationId, invocation.ExpectedCommand, exception.GetType().Name, win32.NativeErrorCode);
            }
            else
            {
                LogFailure(invocation, "start", exception);
            }

            return result with { StartProblem = "Studio could not start the DeckFlow CLI." };
        }
        catch
        {
            reservation?.Dispose();
            throw;
        }

        logger.LogDebug("Agent CLI call {CorrelationId} {Command} started",
            invocation.OperationId, invocation.ExpectedCommand);

        AgentCliRunResult WithCompletion(AgentCliCompletion completion) =>
            result with { Completion = completion, Duration = timeProvider.GetElapsedTime(started) };

        if (reservation is not null)
        {
            // Navigation cancels the page token. ADPT-07 requires a started mutation to finish,
            // while the notice lets the caller reconcile from status.
            var resultReady = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var callerOutcome = new TaskCompletionSource<AgentCliRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new object();

            void Publish(AgentCliRunResult? completed, Exception? failure)
            {
                lock (gate)
                {
                    if (failure is not null)
                    {
                        LogFailure(invocation, "execution", failure);
                        if (resultReady.TrySetException(failure))
                        {
                            callerOutcome.TrySetException(resultReady.Task.Exception!.InnerExceptions);
                        }

                        return;
                    }

                    if (!resultReady.TrySetResult(completed!) ||
                        callerOutcome.TrySetResult(completed!) || completed!.ExitCode is null or 0)
                    {
                        return;
                    }
                }

                try
                {
                    var parse = AgentCliEnvelopeParser.Parse(completed!, invocation);
                    AgentCliFailureLog.WriteWarning(logger, invocation, completed!.Completion, completed.ExitCode,
                        AgentCliFailures.CliErrorCodeOf(parse, invocation), completed.StderrTail, runRoot);
                }
                catch (Exception)
                {
                    // Detached diagnostics must not affect process cleanup or reservation release.
                }
            }

            using var notice = timeProvider.CreateTimer(_ =>
            {
                lock (gate)
                {
                    callerOutcome.TrySetResult(WithCompletion(AgentCliCompletion.StillRunning));
                }
            }, null, limits.StillRunningNotice, Timeout.InfiniteTimeSpan);

            ObserveFault(Task.Run(() => ExecuteAsync(process, invocation, WithCompletion, reservation,
                Publish, CancellationToken.None)));

            return await callerOutcome.Task.ConfigureAwait(false);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline!.Token);
        var execution = ExecuteAsync(process, invocation, WithCompletion, null, null, stop.Token);
        try
        {
            return await execution.WaitAsync(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            try
            {
                process.KillTree();
            }
            catch (Exception exception) when (exception is Win32Exception or AggregateException)
            {
                logger.LogWarning("Agent CLI call {CorrelationId} kill failed {ExceptionType}",
                    invocation.OperationId, exception.GetType().Name);
            }

            var cleanup = LogStoppedExecutionAsync(execution, invocation);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await cleanup.WaitAsync(limits.KillDrainGrace, timeProvider).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                logger.LogWarning("Agent CLI call {CorrelationId} {Command} cleanup is still pending",
                    invocation.OperationId, invocation.ExpectedCommand);
            }
            return WithCompletion(AgentCliCompletion.TimedOut);
        }
    }

    private async Task<AgentCliRunResult> ExecuteAsync(
        IAgentCliProcess process,
        AgentCliInvocation invocation,
        Func<AgentCliCompletion, AgentCliRunResult> withCompletion,
        AgentCliInFlightReservation? reservation,
        Action<AgentCliRunResult?, Exception?>? publish,
        CancellationToken stop)
    {
        Task? pipes = null;
        int? exitCode = null;
        var waitFailurePublished = false;
        try
        {
            // A child may fill stdout before reading stdin, so start both drains before writing.
            var stdout = AgentCliOutputDrain.DrainAsync(process.StandardOutput, limits.StdoutCapBytes, CancellationToken.None);
            var stderr = AgentCliOutputDrain.TailAsync(process.StandardError, limits.StderrTailBytes, CancellationToken.None);
            var output = Task.WhenAll(stdout, stderr);
            var allPipes = Task.WhenAll(output, ObserveStdinAsync(WriteStdinAsync(process, invocation.Stdin), invocation));
            pipes = allPipes;

            async Task WaitForCompletionAsync(CancellationToken exitToken)
            {
                try
                {
                    await process.WaitForExitAsync(exitToken).ConfigureAwait(false);
                    exitCode = process.ExitCode;
                    if (reservation is not null)
                    {
                        reservation.Call.ExitCode = exitCode;
                    }
                }
                catch (Exception exception)
                {
                    ObserveFault(allPipes);
                    if (publish is not null)
                    {
                        waitFailurePublished = true;
                        publish(null, exception);
                        try
                        {
                            // EOF from both pipes is the remaining indication that the child has exited.
                            await output.ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            // The combined pipe task observes these faults along with any stdin fault.
                        }
                    }

                    throw;
                }

                await allPipes.ConfigureAwait(false);
            }

            using var exitCancellation = stop.CanBeCanceled ? new CancellationTokenSource() : null;
            var completion = WaitForCompletionAsync(exitCancellation?.Token ?? CancellationToken.None);
            try
            {
                await completion.WaitAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                using var grace = new CancellationTokenSource(limits.KillDrainGrace, timeProvider);
                try
                {
                    await completion.WaitAsync(grace.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (grace.IsCancellationRequested)
                {
                    ObserveFault(completion);
                    exitCancellation!.Cancel();
                    return withCompletion(AgentCliCompletion.TimedOut);
                }
            }

            var (retained, truncated) = await stdout.ConfigureAwait(false);
            var completed = withCompletion(AgentCliCompletion.Exited) with
            {
                ExitCode = exitCode,
                Stdout = retained,
                StdoutTruncated = truncated,
                StderrTail = await stderr.ConfigureAwait(false)
            };

            if (publish is not null)
            {
                publish(completed, null);
                logger.LogInformation("Agent CLI call {CorrelationId} {Command} finished with exit {ExitCode} after {ElapsedMs} ms",
                    invocation.OperationId, invocation.ExpectedCommand, completed.ExitCode, completed.Duration.TotalMilliseconds);
            }

            return completed;
        }
        catch (Exception exception)
        {
            if (!waitFailurePublished)
            {
                publish?.Invoke(null, exception);
            }

            throw;
        }
        finally
        {
            try
            {
                process.Dispose();
                if (stop.IsCancellationRequested && pipes is not null)
                {
                    try
                    {
                        await pipes.ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or ObjectDisposedException)
                    {
                    }
                }
            }
            catch (Exception exception) when (publish is not null)
            {
                publish(null, exception);
            }
            finally
            {
                reservation?.Dispose();
            }
        }
    }

    private async Task LogStoppedExecutionAsync(Task execution, AgentCliInvocation invocation)
    {
        try
        {
            await execution.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogFailure(invocation, "execution", exception);
        }
    }

    private void LogFailure(AgentCliInvocation invocation, string stage, Exception exception) =>
        logger.LogWarning("Agent CLI call {CorrelationId} {Command} {Stage} failed {ExceptionType}",
            invocation.OperationId, invocation.ExpectedCommand, stage, exception.GetType().Name);

    private static void ObserveFault(Task task) =>
        _ = task.ContinueWith(completed => { _ = completed.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static async Task WriteStdinAsync(IAgentCliProcess process, byte[]? bytes)
    {
        using var stdin = process.StandardInput;
        if (bytes is { Length: > 0 })
        {
            await stdin.WriteAsync(bytes.AsMemory()).ConfigureAwait(false);
        }
    }

    private async Task ObserveStdinAsync(Task stdin, AgentCliInvocation invocation)
    {
        try
        {
            await stdin.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            logger.LogWarning("Agent CLI call {CorrelationId} {Command} stdin pipe fault {ExceptionType}",
                invocation.OperationId, invocation.ExpectedCommand, exception.GetType().Name);
        }
    }
}
