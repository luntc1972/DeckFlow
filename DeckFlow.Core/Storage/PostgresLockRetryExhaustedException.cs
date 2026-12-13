namespace DeckFlow.Core.Storage;

/// <summary>Indicates that a PostgreSQL column migration exhausted its lock retry budget.</summary>
internal sealed class PostgresLockRetryExhaustedException : Exception
{
    /// <summary>Creates an exhaustion error that preserves the last attempt failure.</summary>
    /// <param name="operation">The migration operation.</param>
    /// <param name="attempts">The number of attempts started.</param>
    /// <param name="elapsed">The time spent retrying.</param>
    /// <param name="innerException">The last attempt error or the budget cancellation.</param>
    internal PostgresLockRetryExhaustedException(string operation, int attempts, TimeSpan elapsed, Exception innerException)
        : base($"PostgreSQL lock retry budget exhausted for {operation} after {attempts} attempt(s) and {elapsed:c}.", innerException)
    {
    }
}
