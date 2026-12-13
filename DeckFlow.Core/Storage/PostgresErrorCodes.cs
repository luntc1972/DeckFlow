using Npgsql;

namespace DeckFlow.Core.Storage;

/// <summary>SQL states used by the PostgreSQL retry policies.</summary>
internal static class PostgresErrorCodes
{
    /// <summary>The SQL state reported when PostgreSQL detects a deadlock.</summary>
    internal const string DeadlockDetected = "40P01";

    /// <summary>The SQL state reported when a lock cannot be acquired.</summary>
    internal const string LockNotAvailable = "55P03";

    /// <summary>Determines whether the exception reports a PostgreSQL deadlock.</summary>
    /// <param name="exception">The PostgreSQL exception to inspect.</param>
    /// <returns>Whether the SQL state indicates a deadlock.</returns>
    internal static bool IsDeadlock(PostgresException exception)
        => exception.SqlState == DeadlockDetected;
}
