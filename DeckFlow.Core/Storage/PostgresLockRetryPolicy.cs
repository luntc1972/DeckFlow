namespace DeckFlow.Core.Storage;

/// <summary>Controls PostgreSQL lock waits and the backoff for retries.</summary>
/// <param name="LockTimeout">Server-side lock wait for each attempt.</param>
/// <param name="TotalBudget">Elapsed time allowed for scheduling retries.</param>
/// <param name="InitialDelay">Delay before the second attempt.</param>
/// <param name="MaxDelay">Maximum delay between attempts.</param>
internal sealed record PostgresLockRetryPolicy(TimeSpan LockTimeout, TimeSpan TotalBudget, TimeSpan InitialDelay, TimeSpan MaxDelay)
{
    /// <summary>Gets the server-side lock wait for each attempt.</summary>
    public TimeSpan LockTimeout { get; } = PositiveDuration(LockTimeout, nameof(LockTimeout));

    /// <summary>Gets the elapsed time allowed for scheduling retries.</summary>
    public TimeSpan TotalBudget { get; } = PositiveDuration(TotalBudget, nameof(TotalBudget));

    /// <summary>Gets the delay before the second attempt.</summary>
    public TimeSpan InitialDelay { get; } = PositiveDuration(InitialDelay, nameof(InitialDelay));

    /// <summary>Gets the maximum delay between attempts.</summary>
    public TimeSpan MaxDelay { get; } = PositiveDuration(MaxDelay, nameof(MaxDelay));

    /// <summary>Gets the lock retry policy for production migrations.</summary>
    public static PostgresLockRetryPolicy Default { get; } = new(
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMilliseconds(250),
        TimeSpan.FromSeconds(5));

    private static TimeSpan PositiveDuration(TimeSpan duration, string name)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero, name);
        return duration;
    }
}
