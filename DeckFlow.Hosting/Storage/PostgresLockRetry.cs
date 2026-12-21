using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DeckFlow.Core.Storage;

/// <summary>Retries PostgreSQL migrations after transient lock waits.</summary>
internal static class PostgresLockRetry
{
    /// <summary>Runs an attempt and retries eligible errors with capped backoff within the retry budget.</summary>
    /// <param name="attempt">The operation to run on each attempt.</param>
    /// <param name="policy">The retry budget and backoff settings.</param>
    /// <param name="logger">Optional logger for retry and exhaustion messages.</param>
    /// <param name="operation">The operation name included in log messages.</param>
    /// <param name="cancellationToken">Cancels attempts and backoff delays.</param>
    internal static async Task ExecuteAsync(
        Func<CancellationToken, Task> attempt,
        PostgresLockRetryPolicy policy,
        ILogger? logger,
        string operation,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        var delay = TimeSpan.FromTicks(Math.Min(policy.InitialDelay.Ticks, policy.MaxDelay.Ticks));
        var attempts = 0;
        Exception? lastError = null;

        // Why: One deadline bounds catalog checks, reconnections, transactions, and backoff.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(policy.TotalBudget);
        try
        {
            while (true)
            {
                budget.Token.ThrowIfCancellationRequested();
                attempts++;
                try
                {
                    await attempt(budget.Token).ConfigureAwait(false);
                    return;
                }
                catch (Exception exception) when (IsRetryable(exception))
                {
                    lastError = exception;
                    budget.Token.ThrowIfCancellationRequested();
                    logger?.LogWarning(exception,
                        "Retrying {Operation} after PostgreSQL lock attempt {Attempt} in {DelayMs} ms. Elapsed {ElapsedMs} ms, budget {BudgetMs} ms.",
                        operation, attempts, delay.TotalMilliseconds, stopwatch.Elapsed.TotalMilliseconds, policy.TotalBudget.TotalMilliseconds);
                    await Task.Delay(delay, budget.Token).ConfigureAwait(false);
                    // Why: Unsigned ticks let us double any positive TimeSpan before applying the cap.
                    var nextDelayTicks = Math.Min(2UL * (ulong)delay.Ticks, (ulong)policy.MaxDelay.Ticks);
                    delay = TimeSpan.FromTicks((long)nextDelayTicks);
                }
            }
        }
        catch (Exception exception) when (budget.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var elapsed = stopwatch.Elapsed;
            var exhaustion = new PostgresLockRetryExhaustedException(
                operation, attempts, elapsed, lastError ?? exception);
            logger?.LogError(exhaustion,
                "PostgreSQL lock retry budget exhausted for {Operation} after {Attempts} attempts. Elapsed {ElapsedMs} ms, budget {BudgetMs} ms.",
                operation, attempts, elapsed.TotalMilliseconds, policy.TotalBudget.TotalMilliseconds);
            throw exhaustion;
        }
    }

    /// <summary>Identifies PostgreSQL lock errors and Npgsql client timeouts.</summary>
    /// <param name="exception">The exception from a migration attempt.</param>
    /// <returns>Whether the operation should be retried.</returns>
    internal static bool IsRetryable(Exception exception)
    {
        if (exception is PostgresException postgresException)
        {
            // Why: Retry deadlocks here so the outer schema retry cannot restart the column budget.
            return postgresException.SqlState == PostgresErrorCodes.LockNotAvailable || PostgresErrorCodes.IsDeadlock(postgresException);
        }

        if (exception is NpgsqlException)
        {
            for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
            {
                if (inner is TimeoutException)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
