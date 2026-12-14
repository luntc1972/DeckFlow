using System.Diagnostics;
using DeckFlow.Core.Storage;
using Npgsql;

namespace DeckFlow.Core.Tests.Storage;

public sealed class PostgresLockRetryTests
{
    private const string Operation = "sources.harvested_utc";

    private static readonly PostgresLockRetryPolicy FastPolicy = new(
        TimeSpan.FromMilliseconds(1),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromMilliseconds(1),
        TimeSpan.FromMilliseconds(1));

    /// <summary>Verifies that transient lock errors and deadlocks both retry within one budget.</summary>
    /// <param name="sqlState">The SQLSTATE returned by the first two attempts.</param>
    [Theory]
    [InlineData("55P03")]
    [InlineData("40P01")]
    public async Task ExecuteAsync_RetryableErrorTwiceThenSuccess_RetriesUntilSuccess(string sqlState)
    {
        var attempts = 0;
        await Run(
            _ => ++attempts <= 2 ? Task.FromException(PostgresTestErrors.Create(sqlState)) : Task.CompletedTask,
            FastPolicy);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task ExecuteAsync_ClientTimeoutThenSuccess_Retries()
    {
        var attempts = 0;
        var timeout = new NpgsqlException("Exception while reading from stream", new TimeoutException());
        await Run(
            _ => ++attempts == 1 ? Task.FromException(timeout) : Task.CompletedTask,
            FastPolicy);

        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData("42601")]
    [InlineData(null)]
    public async Task ExecuteAsync_NonRetryableError_RethrowsWithoutRetry(string? sqlState)
    {
        var attempts = 0;
        Exception original = sqlState is null ? new InvalidOperationException("test") : PostgresTestErrors.Create(sqlState);
        var exception = await Record.ExceptionAsync(() => Run(_ =>
        {
            attempts++;
            return Task.FromException(original);
        }, FastPolicy));

        Assert.Same(original, exception);
        Assert.Equal(1, attempts);
    }

    /// <summary>Verifies that budget exhaustion preserves the final lock error as its cause.</summary>
    /// <param name="sqlState">The SQLSTATE returned by every attempt.</param>
    [Theory]
    [InlineData("55P03")]
    [InlineData("40P01")]
    public async Task ExecuteAsync_BudgetExhausted_WrapsLastLockError(string sqlState)
    {
        var attempts = 0;
        PostgresException? lastError = null;
        var policy = WithBudget(TimeSpan.FromMilliseconds(100));
        var stopwatch = Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<PostgresLockRetryExhaustedException>(() => Run(_ =>
        {
            attempts++;
            var error = PostgresTestErrors.Create(sqlState);
            lastError = error;
            return Task.FromException(error);
        }, policy));
        var elapsed = stopwatch.Elapsed;

        Assert.Same(lastError, exception.InnerException);
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
        Assert.Contains("sources.harvested_utc", exception.Message);
        Assert.Contains($"after {attempts} attempt", exception.Message);
        Assert.True(attempts > 1);
        Assert.InRange(elapsed, policy.TotalBudget - TimeSpan.FromMilliseconds(10),
            policy.TotalBudget + TimeSpan.FromSeconds(1));
    }

    /// <summary>Verifies that a single blocked attempt receives budget cancellation.</summary>
    [Fact]
    public async Task ExecuteAsync_AttemptBlockedOnToken_ExhaustsWithinBudget()
    {
        var policy = WithBudget(TimeSpan.FromMilliseconds(100));
        var stopwatch = Stopwatch.StartNew();
        var upperBound = policy.TotalBudget + TimeSpan.FromSeconds(1);

        var exception = await Assert.ThrowsAsync<PostgresLockRetryExhaustedException>(() =>
            Run(
                token => Task.Delay(Timeout.InfiniteTimeSpan, token),
                policy)
            .WaitAsync(upperBound));

        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
        Assert.Contains("after 1 attempt", exception.Message);
        Assert.True(stopwatch.Elapsed <= upperBound,
            $"Expected the blocked attempt to stop within {upperBound}. Elapsed time was {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task ExecuteAsync_CancelledDuringBackoff_ThrowsOperationCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;
        var policy = WithBudget(TimeSpan.FromSeconds(10), delay: TimeSpan.FromSeconds(5));
        var run = Run(_ =>
        {
            attempts++;
            return Task.FromException(PostgresTestErrors.Create("55P03"));
        }, policy, cancellationToken: cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData("55P03", true)]
    [InlineData("57014", false)]
    [InlineData("40P01", true)]
    [InlineData("42701", false)]
    public void IsRetryable_PostgresError_MatchesLockNotAvailableOnly(string sqlState, bool expected)
    {
        Assert.Equal(expected, PostgresLockRetry.IsRetryable(PostgresTestErrors.Create(sqlState)));
    }

    [Fact]
    public void IsRetryable_NestedNpgsqlTimeout_ReturnsTrue()
    {
        var exception = new NpgsqlException("test", new InvalidOperationException("test", new TimeoutException()));

        Assert.True(PostgresLockRetry.IsRetryable(exception));
    }

    [Fact]
    public void IsRetryable_OperationCanceled_ReturnsFalse()
    {
        Assert.False(PostgresLockRetry.IsRetryable(new OperationCanceledException()));
    }

    private static PostgresLockRetryPolicy WithBudget(TimeSpan budget, TimeSpan? delay = null)
        => new(FastPolicy.LockTimeout, budget, delay ?? FastPolicy.InitialDelay, delay ?? FastPolicy.MaxDelay);

    private static Task Run(
        Func<CancellationToken, Task> attempt,
        PostgresLockRetryPolicy policy,
        CancellationToken cancellationToken = default)
        => PostgresLockRetry.ExecuteAsync(attempt, policy, logger: null, operation: Operation, cancellationToken: cancellationToken);
}
